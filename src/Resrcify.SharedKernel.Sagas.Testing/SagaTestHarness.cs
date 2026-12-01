using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Resrcify.SharedKernel.Abstractions.Sagas;
using Resrcify.SharedKernel.Abstractions.DomainDrivenDesign;
using Resrcify.SharedKernel.Sagas.Data;
using Resrcify.SharedKernel.Sagas.Runtime;

namespace Resrcify.SharedKernel.Sagas.Testing;

/// <summary>
/// Runs one saga of <typeparamref name="TSaga"/> without a bus or a database: <see cref="HandleAsync{TMessage}"/>
/// hands it a message as Rebus would (the first one must start it), <see cref="AdvanceAsync"/> moves the clock and
/// delivers the timeouts that come due, in order, each at its time. What it sent, scheduled, asked and moved through is
/// recorded, and what its data raised (a domain aggregate's events); a message it doesn't save (ignored, unexpected, a
/// stale timeout) changes nothing. A message that throws keeps none of its timeouts, requests, sends or events (as the
/// database's rollback), a timeout stays due; its data may be half changed, so the harness then refuses further
/// messages.
/// </summary>
/// <remarks>
/// The saga is the one given: its dependencies are the test's (substitutes, an in-memory DbContext). Its data is the
/// instance the saga created (a domain aggregate's factory, or the data's constructor) and changes in place.
/// </remarks>
public sealed class SagaTestHarness<TSaga, TData, TState>
    where TSaga : StateMachineSaga<TData, TState>
    where TData : class, ISagaData<TState>
    where TState : struct, Enum
{
    private static readonly MethodInfo HandleMethod = typeof(SagaTestHarness<TSaga, TData, TState>)
        .GetMethod(nameof(HandleAsync), BindingFlags.Public | BindingFlags.Instance)!;

    private readonly TSaga _saga;
    private readonly string _name;
    private readonly ILogger _logger;
    private readonly InMemorySagaRequestStore _requests = new();
    private readonly List<SagaSend> _sent = [];
    private readonly List<SagaScheduledTimeout> _timeouts = [];
    private readonly List<SagaTransitionRecord> _transitions = [];
    private readonly List<string> _outcomes = [];
    private readonly List<IDomainEvent> _domainEvents = [];
    private SagaEnvelope<TData, TState>? _instance;
    private Exception? _failed;

    /// <param name="saga">The saga, with the test's dependencies.</param>
    /// <param name="time">The clock; a new one at 2026-01-01 00:00 UTC when <see langword="null"/>.</param>
    /// <param name="name">The saga's name, as <c>AddSaga</c> would give it.</param>
    /// <param name="logger">Where an unexpected message is logged; nowhere when <see langword="null"/>.</param>
    public SagaTestHarness(
        TSaga saga,
        FakeTimeProvider? time = null,
        string? name = null,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(saga);
        _saga = saga;
        Time = time ?? new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        _name = name ?? typeof(TSaga).Name;
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>The clock: advance it with <see cref="AdvanceAsync"/> to deliver the timeouts.</summary>
    public FakeTimeProvider Time { get; }

    /// <summary>The saga's data; <see langword="null"/> until a message started it.</summary>
    public TData? Data => _instance?.Data;

    /// <summary>The saga's id; <see cref="Guid.Empty"/> until a message started it.</summary>
    public Guid SagaId => _instance?.Id ?? Guid.Empty;

    /// <summary>The saga's state.</summary>
    public TState State => _instance?.State ?? throw new InvalidOperationException("The saga hasn't started.");

    /// <summary>When the saga entered <see cref="State"/>.</summary>
    public DateTime StateEnteredOnUtc => _instance?.StateEnteredOnUtc ?? throw new InvalidOperationException("The saga hasn't started.");

    public bool IsFinished => _instance?.IsFinished ?? false;

    /// <summary>The timeouts the saga holds, by name: the ticket each scheduled one must carry.</summary>
    public IReadOnlyDictionary<string, SagaTimeoutTicket> TimeoutTickets
        => _instance?.Timeouts ?? new Dictionary<string, SagaTimeoutTicket>(StringComparer.Ordinal);

    /// <summary>Everything the saga sent (and published), in order.</summary>
    public IReadOnlyList<SagaSend> Sent => _sent;

    /// <summary>The timeouts scheduled and not yet delivered.</summary>
    public IReadOnlyList<SagaScheduledTimeout> Timeouts => _timeouts;

    /// <summary>Every state change, in order.</summary>
    public IReadOnlyList<SagaTransitionRecord> Transitions => _transitions;

    /// <summary>The requests the saga waits for.</summary>
    public IReadOnlyList<SagaPendingRequest> Requests => _requests.All;

    /// <summary>What became of each message (<c>handled</c>, <c>ignored</c>, <c>unexpected</c>, <c>stale_timeout</c>, <c>finished</c>).</summary>
    public IReadOnlyList<string> Outcomes => _outcomes;

    /// <summary>
    /// The domain events the saga's data raised (<c>AggregateSagaData</c>) in the messages it saved, in order: what the
    /// outbox would have stored. A message not saved (ignored, failed) raised none.
    /// </summary>
    public IReadOnlyList<IDomainEvent> DomainEvents => _domainEvents;

    /// <summary>The messages of <typeparamref name="TMessage"/> sent so far.</summary>
    public IReadOnlyList<TMessage> SentOf<TMessage>()
        where TMessage : class
        => [.. _sent.Select(send => send.Message).OfType<TMessage>()];

    /// <summary>The domain events of <typeparamref name="TEvent"/> raised so far.</summary>
    public IReadOnlyList<TEvent> DomainEventsOf<TEvent>()
        where TEvent : IDomainEvent
        => [.. _domainEvents.OfType<TEvent>()];

    /// <summary>Forgets what was sent so far.</summary>
    public void ClearSent()
        => _sent.Clear();

    /// <summary>Forgets the domain events raised so far.</summary>
    public void ClearDomainEvents()
        => _domainEvents.Clear();

    /// <summary>The saga stops waiting for a request, as a reply would make it.</summary>
    public bool Answer(string kind, string itemKey)
        => _requests.Remove(kind, itemKey);

    /// <summary>Hands <paramref name="message"/> to the saga; returns what became of it.</summary>
    public async Task<string> HandleAsync<TMessage>(
        TMessage message,
        IReadOnlyDictionary<string, string>? headers = null,
        CancellationToken cancellationToken = default)
        where TMessage : class
    {
        ArgumentNullException.ThrowIfNull(message);
        if (_failed is not null)
            throw new InvalidOperationException(
                "A message this saga handled threw: its data may be half changed (a database would have rolled it back), " +
                "so the harness handles nothing more. Test the failure on its own harness.", _failed);

        var isNew = _instance is null;
        var saga = _instance ?? new SagaEnvelope<TData, TState> { Id = Guid.NewGuid() };
        var heldTimeouts = new Dictionary<string, SagaTimeoutTicket>(saga.Timeouts, StringComparer.Ordinal);
        var runtime = new SagaRuntime(Time, _requests.Begin());
        SagaOutcome outcome;
        try
        {
            outcome = await SagaDispatcher.HandleAsync(
                _saga,
                _name,
                saga,
                isNew,
                message,
                headers ?? new Dictionary<string, string>(StringComparer.Ordinal),
                runtime,
                _logger,
                cancellationToken);
        }
        catch (Exception exception)
        {
            // As the database's rollback: nothing of the message is kept (its timeouts, requests, sends, events).
            Fail(saga, heldTimeouts, exception);
            throw;
        }

        _outcomes.Add(outcome.Name);
        if (outcome.Saves)
            Save(saga, runtime.TakeChanges(saga.Id));
        else
            _requests.Discard();
        return outcome.Name;
    }

    /// <summary>
    /// Moves the clock by <paramref name="by"/>, delivering every timeout that comes due on the way, in the order they
    /// come due, each with the clock at its due time (a timeout one of them schedules is delivered too, when it is due
    /// within the advance).
    /// </summary>
    public async Task AdvanceAsync(TimeSpan by, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(by, TimeSpan.Zero);
        var until = Time.GetUtcNow() + by;
        while (_timeouts.Where(timeout => timeout.DueOnUtc <= until.UtcDateTime).MinBy(timeout => timeout.DueOnUtc) is { } next)
        {
            if (next.DueOnUtc > Time.GetUtcNow().UtcDateTime)
                Time.SetUtcNow(new DateTimeOffset(next.DueOnUtc, TimeSpan.Zero));
            _timeouts.Remove(next);
            try
            {
                await DeliverAsync(next.Delivery, cancellationToken);
            }
            catch (Exception)
            {
                // A timeout whose handling threw is still due (production would deliver it again).
                _timeouts.Add(next);
                throw;
            }
        }
        if (until > Time.GetUtcNow())
            Time.SetUtcNow(until);
    }

    private Task DeliverAsync(SagaSend delivery, CancellationToken cancellationToken)
        => (Task)HandleMethod
            .MakeGenericMethod(delivery.Message.GetType())
            .Invoke(this, [delivery.Message, delivery.Headers, cancellationToken])!;

    private void Fail(SagaEnvelope<TData, TState> saga, Dictionary<string, SagaTimeoutTicket> heldTimeouts, Exception exception)
    {
        _failed = exception;
        _requests.Discard();
        saga.Timeouts.Clear();
        foreach (var (name, ticket) in heldTimeouts)
            saga.Timeouts[name] = ticket;
        if (saga.Data is IAggregateRoot aggregate)
            aggregate.ClearDomainEvents();
    }

    private void Save(SagaEnvelope<TData, TState> saga, SagaChanges changes)
    {
        if (saga.Data is IAggregateRoot aggregate)
        {
            _domainEvents.AddRange(aggregate.GetDomainEvents());
            aggregate.ClearDomainEvents();
        }
        _instance = saga;
        _sent.AddRange(changes.Sends);
        _timeouts.RemoveAll(timeout => changes.Cancelled.Contains(timeout.Ticket));
        foreach (var scheduled in changes.Scheduled)
        {
            _timeouts.RemoveAll(timeout => timeout.Name == scheduled.Name);
            _timeouts.Add(scheduled);
        }
        _transitions.AddRange(changes.Transitions);
        _requests.Commit(changes.Requests);
    }
}
