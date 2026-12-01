using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Resrcify.SharedKernel.Results.Primitives;

namespace Resrcify.SharedKernel.Abstractions.Sagas;

/// <summary>
/// The service's sagas as an operator sees them: which run, in which state and for how long, one saga in full, stopping
/// one that is stuck and resuming one that was stopped. The sagas package implements it (registered, scoped, by
/// <c>AddSagas</c>); the Web package maps it to admin endpoints (<c>MapSagaAdministration</c>). A stop and a resume work
/// on the saga tables alone, so a saga whose state no longer reads is shown and can be stopped too.
/// </summary>
/// <remarks>
/// A stop and a resume publish <see cref="SagaStopped"/> / <see cref="SagaResumed"/> (the mediator's notifications)
/// before they save: a handler changes the service's own aggregates in the same DbContext (and doesn't save), so what the
/// service records of it, and the domain events it raises, are saved with the stop in its one transaction.
/// </remarks>
public interface ISagaAdministration
{
    /// <summary>The most sagas one listing shows.</summary>
    public const int MaxTake = 500;

    /// <summary>The longest reason a stop or a resume takes (it is recorded in the saga's transitions).</summary>
    public const int MaxReasonLength = 150;

    /// <summary>The sagas <paramref name="filter"/> picks, the longest idle first.</summary>
    Task<IReadOnlyList<SagaSummary>> ListAsync(SagaFilter filter, CancellationToken cancellationToken = default);

    /// <summary>One saga in full: its data, its scheduled timeouts, what it waits for and its last transitions.</summary>
    Task<Result<SagaDetails>> GetAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Stops a saga that isn't finished: it finishes where it is (every message it gets from then on is ignored), its
    /// timeouts not yet sent are held back (kept in its data, for a resume), and a transition records
    /// <paramref name="reason"/>. What it waits for stays: a reply that comes is still settled, and a resume takes back
    /// what expired. A message the saga is handling meanwhile doesn't save (its revision moved) and finds it finished
    /// when it's tried again. Fails without a reason, when no saga has the id, when it has finished, or when it changed
    /// meanwhile.
    /// </summary>
    Task<Result<SagaSummary>> StopAsync(Guid id, string reason, CancellationToken cancellationToken = default);

    /// <summary>
    /// Resumes a saga that was stopped (<see cref="StopAsync"/>; not one that finished by itself) where it stopped: it
    /// handles its messages again, its timeouts held back are sent at their time (at once when that has passed), and a
    /// transition records <paramref name="reason"/>. Fails without a reason, when no saga has the id, when it wasn't
    /// stopped, when its state machine no longer has its state, when a timeout it holds can no longer be sent (the outbox
    /// has cleaned up its message, 7 days after the stop by default), or when it changed meanwhile.
    /// </summary>
    Task<Result<SagaSummary>> ResumeAsync(Guid id, string reason, CancellationToken cancellationToken = default);
}

/// <summary>Which sagas <see cref="ISagaAdministration.ListAsync"/> lists.</summary>
/// <param name="Saga">Only this saga's (its name, as <c>AddSaga</c> registered it); all when <see langword="null"/>.</param>
/// <param name="State">Only those in this state; all when <see langword="null"/>.</param>
/// <param name="IdleFor">Only those that have handled nothing for at least this long (a stuck one).</param>
/// <param name="IncludeFinished">Finished (and stopped) sagas too, kept until the monitor's retention removes them.</param>
/// <param name="Take">At most this many (1 to <see cref="ISagaAdministration.MaxTake"/>).</param>
public sealed record SagaFilter(
    string? Saga = null,
    string? State = null,
    TimeSpan? IdleFor = null,
    bool IncludeFinished = false,
    int Take = 100);

/// <summary>A saga at a glance.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Saga">Its saga's name.</param>
/// <param name="State">Its state, as stored.</param>
/// <param name="IsFinished">Whether it has finished (by itself, or stopped).</param>
/// <param name="CreatedOnUtc">When it started.</param>
/// <param name="StateEnteredOnUtc">When it entered <paramref name="State"/>.</param>
/// <param name="UpdatedOnUtc">When it last handled a message.</param>
/// <param name="FinishedOnUtc">When it finished.</param>
/// <param name="StoppedOnUtc">When it was stopped; <see langword="null"/> unless it is stopped (resumable).</param>
/// <param name="PendingRequests">How many requests it waits for.</param>
public sealed record SagaSummary(
    Guid Id,
    string Saga,
    string State,
    bool IsFinished,
    DateTime CreatedOnUtc,
    DateTime StateEnteredOnUtc,
    DateTime UpdatedOnUtc,
    DateTime? FinishedOnUtc,
    DateTime? StoppedOnUtc,
    int PendingRequests);

/// <summary>A saga in full.</summary>
/// <param name="Summary">The saga at a glance.</param>
/// <param name="Data">Its data, as stored (a JSON object).</param>
/// <param name="Timeouts">The timeouts it has scheduled and not yet had, by name (held back while it is stopped).</param>
/// <param name="Requests">What it waits for, by kind.</param>
/// <param name="Transitions">Its last 100 state changes, stops and resumes, the latest first.</param>
public sealed record SagaDetails(
    SagaSummary Summary,
    JsonElement Data,
    IReadOnlyList<SagaTimeoutView> Timeouts,
    IReadOnlyList<SagaRequestsView> Requests,
    IReadOnlyList<SagaTransitionView> Transitions);

/// <summary>A timeout a saga has scheduled.</summary>
public sealed record SagaTimeoutView(string Name, DateTime DueOnUtc);

/// <summary>The requests of one kind a saga waits for.</summary>
/// <param name="Kind">The request's kind.</param>
/// <param name="Count">How many it waits for.</param>
/// <param name="OldestSentOnUtc">When the oldest was sent.</param>
/// <param name="NextDeadlineOnUtc">The earliest deadline (when that one is taken back).</param>
public sealed record SagaRequestsView(string Kind, int Count, DateTime OldestSentOnUtc, DateTime NextDeadlineOnUtc);

/// <summary>A state change, a stop (<c>Stopped: …</c>) or a resume (<c>Resumed: …</c>).</summary>
public sealed record SagaTransitionView(string? FromState, string ToState, string Message, bool Finished, DateTime OccurredOnUtc);
