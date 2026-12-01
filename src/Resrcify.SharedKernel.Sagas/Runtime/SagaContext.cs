using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Resrcify.SharedKernel.Abstractions.Sagas;
using Resrcify.SharedKernel.MessageBus.ScatterGather;
using Resrcify.SharedKernel.Sagas.Data;
using Resrcify.SharedKernel.Sagas.Definitions;
using Resrcify.SharedKernel.Sagas.Diagnostics;
using Resrcify.SharedKernel.Sagas.Requests;
using RebusHeaders = Rebus.Messages.Headers;

namespace Resrcify.SharedKernel.Sagas.Runtime;

/// <summary>
/// What a saga's action works with while it handles a message: its data, the clock (fixed for the message), and the
/// sends, timeouts and requests, which are saved with the data (through the outbox, once the save committed).
/// </summary>
public sealed class SagaContext<TData, TState>
    where TData : class, ISagaData<TState>
    where TState : struct, Enum
{
    private readonly SagaRuntime _runtime;
    private readonly SagaChanges _changes;
    private readonly IStateRule<TState> _rule;
    private readonly SagaEnvelope<TData, TState> _saga;

    internal SagaContext(
        string sagaName,
        SagaEnvelope<TData, TState> saga,
        bool isNew,
        IReadOnlyDictionary<string, string> headers,
        SagaRuntime runtime,
        IStateRule<TState> rule)
    {
        SagaName = sagaName;
        _saga = saga;
        Data = saga.Data ?? throw new InvalidOperationException($"Saga {sagaName} {saga.Id} has no data.");
        IsNew = isNew;
        Headers = headers;
        _runtime = runtime;
        _rule = rule;
        _changes = runtime.ChangesFor(saga.Id);
        UtcNow = runtime.Time.GetUtcNow().UtcDateTime;
    }

    /// <summary>The saga's name, as registered.</summary>
    public string SagaName { get; }

    /// <summary>The saga's data: change it freely, it is saved once the message has been handled.</summary>
    public TData Data { get; }

    /// <summary>The saga's id.</summary>
    public Guid SagaId => _saga.Id;

    /// <summary>The saga's state (the data's): what it is doing as this message arrived, until it transitions.</summary>
    public TState State => _saga.State;

    /// <summary>When the saga entered <see cref="State"/>.</summary>
    public DateTime StateEnteredOnUtc => _saga.StateEnteredOnUtc;

    /// <summary>Whether this message started the saga.</summary>
    public bool IsNew { get; }

    /// <summary>Now, on the container's clock, the same throughout the message.</summary>
    public DateTime UtcNow { get; }

    /// <summary>The message's headers.</summary>
    public IReadOnlyDictionary<string, string> Headers { get; }

    /// <summary>The state an action moved the saga to, if any.</summary>
    internal TState? RequestedState { get; private set; }

    /// <summary>Whether an action finished the saga.</summary>
    internal bool RequestedFinish { get; private set; }

    /// <summary>Sends <paramref name="message"/> to the queue its type is routed to.</summary>
    public void Send(object message, IReadOnlyDictionary<string, string>? headers = null)
    {
        ArgumentNullException.ThrowIfNull(message);
        _changes.Sends.Add(new SagaSend(SagaDelivery.Send, message, Copy(headers)));
    }

    /// <summary>Sends <paramref name="message"/> to this service's input queue, for this saga (or anyone).</summary>
    public void SendLocal(object message, IReadOnlyDictionary<string, string>? headers = null)
    {
        ArgumentNullException.ThrowIfNull(message);
        var withSaga = Copy(headers);
        withSaga[SagaHeaders.SagaId] = SagaId.ToString("D");
        _changes.Sends.Add(new SagaSend(SagaDelivery.SendLocal, message, withSaga));
    }

    /// <summary>Publishes <paramref name="integrationEvent"/>.</summary>
    public void Publish(object integrationEvent)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        _changes.Sends.Add(new SagaSend(SagaDelivery.Publish, integrationEvent, new Dictionary<string, string>(StringComparer.Ordinal)));
    }

    /// <summary>
    /// Delivers <paramref name="timeout"/> to this saga at <paramref name="dueOnUtc"/> (at once when that has passed),
    /// replacing a <typeparamref name="TTimeout"/> scheduled before. Timeouts are named by type.
    /// </summary>
    public void Schedule<TTimeout>(TTimeout timeout, DateTime dueOnUtc)
        where TTimeout : class
    {
        ArgumentNullException.ThrowIfNull(timeout);
        var name = NameOf<TTimeout>();
        Unschedule(name);

        var ticket = Guid.NewGuid();
        var due = dueOnUtc.Kind == DateTimeKind.Local
            ? dueOnUtc.ToUniversalTime()
            : DateTime.SpecifyKind(dueOnUtc, DateTimeKind.Utc);
        var headers = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [SagaHeaders.SagaId] = SagaId.ToString("D"),
            [SagaHeaders.TimeoutName] = name,
            [SagaHeaders.TimeoutTicket] = ticket.ToString("D"),
        };
        _saga.Timeouts[name] = new SagaTimeoutTicket(ticket, due);
        _changes.Scheduled.Add(new SagaScheduledTimeout(
            name,
            ticket,
            due,
            new SagaSend(SagaDelivery.SendLocal, timeout, headers)));
    }

    /// <summary>Delivers <paramref name="timeout"/> to this saga after <paramref name="delay"/>.</summary>
    public void Schedule<TTimeout>(TTimeout timeout, TimeSpan delay)
        where TTimeout : class
        => Schedule(timeout, UtcNow + delay);

    /// <summary>Cancels the <typeparamref name="TTimeout"/> scheduled; false when none is.</summary>
    public bool Unschedule<TTimeout>()
        where TTimeout : class
        => Unschedule(NameOf<TTimeout>());

    /// <summary>When the <typeparamref name="TTimeout"/> scheduled is due; <see langword="null"/> when none is.</summary>
    public DateTime? DueOf<TTimeout>()
        where TTimeout : class
        => _saga.Timeouts.TryGetValue(NameOf<TTimeout>(), out var ticket) ? ticket.DueOnUtc : null;

    /// <summary>
    /// Sends <paramref name="request"/> with the scatter headers (this saga's id, <paramref name="itemKey"/>,
    /// <paramref name="kind"/>), which a SharedKernel responder copies onto its reply: the reply (or its
    /// <c>ScatterRequestFailed</c>) goes to the <c>ISagaReplyHandler</c> of its type. The request is waited for until
    /// <paramref name="deadline"/> (also its time to be received: a responder drops it after that); then
    /// <see cref="TakeExpiredAsync"/> hands it back. Asking for an item already waited for starts its wait again.
    /// </summary>
    public void Request(string kind, string itemKey, object request, TimeSpan deadline)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        ArgumentNullException.ThrowIfNull(itemKey);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(deadline, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(deadline, ScatterGatherTransport.MaxTimeout);

        // The ask's ticket rides in the item key the responder copies back, so a late reply to an earlier ask of the
        // same item can't settle this one.
        var ticket = Guid.NewGuid();
        var headers = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [ScatterHeaders.BatchId] = SagaId.ToString("D"),
            [ScatterHeaders.ItemKey] = SagaRequestTicket.Format(itemKey, ticket),
            [ScatterHeaders.Kind] = kind,
            [RebusHeaders.TimeToBeReceived] = deadline.ToString("c", CultureInfo.InvariantCulture),
        };
        _changes.Sends.Add(new SagaSend(SagaDelivery.Send, request, headers));
        _changes.Requests.RemoveAll(pending => pending.Kind == kind && pending.ItemKey == itemKey);
        _changes.Requests.Add(new SagaPendingRequest(kind, itemKey, UtcNow, UtcNow + deadline, ticket));
    }

    /// <summary>The requests of <paramref name="kind"/> waited for: those within their deadline, and those sent now.</summary>
    public async Task<int> CountInFlightAsync(string kind, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        // An item asked again in this message replaces its stored request: counted once, as the new ask.
        var asked = _changes.Requests
            .Where(pending => pending.Kind == kind)
            .Select(pending => pending.ItemKey)
            .ToList();
        var stored = await _runtime.Requests.CountInFlightAsync(SagaId, kind, UtcNow, asked, cancellationToken);
        return stored + asked.Count;
    }

    /// <summary>How many more requests of <paramref name="kind"/> may be sent with at most <paramref name="cap"/> waited for.</summary>
    public async Task<int> FreeSlotsAsync(string kind, int cap, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cap);
        return Math.Max(0, cap - await CountInFlightAsync(kind, cancellationToken));
    }

    /// <summary>
    /// The item keys of the requests of <paramref name="kind"/> whose deadline has passed unanswered, oldest first, at
    /// most <paramref name="max"/>: no longer waited for (a reply that still comes is handled, as late).
    /// </summary>
    public async Task<IReadOnlyList<string>> TakeExpiredAsync(
        string kind,
        int max = int.MaxValue,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(max);
        var expired = await _runtime.Requests.TakeExpiredAsync(SagaId, kind, UtcNow, max, cancellationToken);
        if (expired.Count > 0)
            SagaDiagnostics.RecordRequestsExpired(SagaName, kind, expired.Count);
        return expired;
    }

    /// <summary>Moves the saga to <paramref name="state"/> once the actions have run; the rule must declare it (<c>MayTransitionTo</c>).</summary>
    public void TransitionTo(TState state)
    {
        if (!_rule.Targets().Contains(state))
            throw new InvalidOperationException(
                $"The rule for {_rule.MessageType.Name} doesn't declare a transition to {state} (MayTransitionTo).");
        RequestedState = state;
    }

    /// <summary>Finishes the saga once the actions have run; the rule must declare it (<c>MayFinish</c>).</summary>
    public void Finish()
    {
        if (!_rule.MayFinishSaga && !_rule.Finishes)
            throw new InvalidOperationException($"The rule for {_rule.MessageType.Name} doesn't declare that it may finish the saga (MayFinish).");
        RequestedFinish = true;
    }

    internal static string NameOf<TTimeout>()
        => typeof(TTimeout).Name;

    private bool Unschedule(string name)
    {
        if (!_saga.Timeouts.Remove(name, out var ticket))
            return false;
        _changes.Cancelled.Add(ticket.Id);
        _changes.Scheduled.RemoveAll(scheduled => scheduled.Ticket == ticket.Id);
        return true;
    }

    private static Dictionary<string, string> Copy(IReadOnlyDictionary<string, string>? headers)
        => headers is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : headers.ToDictionary(header => header.Key, header => header.Value, StringComparer.Ordinal);
}
