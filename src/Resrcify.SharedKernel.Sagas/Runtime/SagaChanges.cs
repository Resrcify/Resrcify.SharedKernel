using System;
using System.Collections.Generic;

namespace Resrcify.SharedKernel.Sagas.Runtime;

/// <summary>How a message a saga sends goes out.</summary>
public enum SagaDelivery
{
    /// <summary>To the queue its type is routed to (<c>AddRequest</c>, <c>AddMessage(sendTo:)</c>).</summary>
    Send,

    /// <summary>To the service's own input queue.</summary>
    SendLocal,

    /// <summary>Published as an integration event.</summary>
    Publish,
}

/// <summary>A message a saga sends, with its headers.</summary>
/// <param name="Delivery">How it goes out.</param>
/// <param name="Message">The message.</param>
/// <param name="Headers">Its headers.</param>
public sealed record SagaSend(
    SagaDelivery Delivery,
    object Message,
    IReadOnlyDictionary<string, string> Headers);

/// <summary>A timeout a saga scheduled: its ticket, when it is due and the message that delivers it.</summary>
public sealed record SagaScheduledTimeout(
    string Name,
    Guid Ticket,
    DateTime DueOnUtc,
    SagaSend Delivery);

/// <summary>
/// A state change: from (none when the saga started), to, the message that made it, whether the saga finished with it,
/// when. A saga that finishes in the state it is in records one too (from and to the same).
/// </summary>
public sealed record SagaTransitionRecord(
    string? From,
    string To,
    string Message,
    bool Finished,
    DateTime OccurredOnUtc);

/// <summary>A request a saga sent, awaiting its reply until its deadline.</summary>
public sealed record SagaPendingRequest(
    string Kind,
    string ItemKey,
    DateTime SentOnUtc,
    DateTime DeadlineOnUtc,
    Guid Ticket = default);

/// <summary>
/// What handling one message changed for one saga beside its data: written by the storage in the save that stores the
/// data (or by the test harness).
/// </summary>
internal sealed class SagaChanges
{
    public List<SagaSend> Sends { get; } = [];

    public List<SagaScheduledTimeout> Scheduled { get; } = [];

    /// <summary>The tickets of timeouts cancelled or replaced: their outbox messages are marked processed.</summary>
    public List<Guid> Cancelled { get; } = [];

    public List<SagaTransitionRecord> Transitions { get; } = [];

    public List<SagaPendingRequest> Requests { get; } = [];

    public bool IsEmpty
        => Sends.Count == 0 &&
            Scheduled.Count == 0 &&
            Cancelled.Count == 0 &&
            Transitions.Count == 0 &&
            Requests.Count == 0;
}
