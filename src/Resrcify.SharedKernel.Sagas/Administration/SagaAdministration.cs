using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Abstractions.Sagas;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Sagas.Data;
using Resrcify.SharedKernel.Sagas.Runtime;
using Resrcify.SharedKernel.Sagas.Serialization;
using Resrcify.SharedKernel.Sagas.Storage;
using Resrcify.SharedKernel.UnitOfWork.Outbox;
using Resrcify.SharedKernel.UnitOfWork.Primitives;

namespace Resrcify.SharedKernel.Sagas.Administration;

/// <summary><see cref="ISagaAdministration"/> on the sagas' tables in <typeparamref name="TDbContext"/>.</summary>
/// <remarks>
/// A stop holds a saga's timeouts back by marking their outbox messages processed and keeping them in its data; a resume
/// sends them again by opening those messages back up (as the monitor does for a lost timeout). Their ids are the
/// timeouts' tickets, so the saga takes them. The outbox cleans processed messages up after its retention (7 days by
/// default): a saga stopped longer than that can't be resumed, and says so.
/// </remarks>
internal sealed partial class SagaAdministration<TDbContext>(
    TDbContext context,
    SagaTypeRegistry registry,
    IPublisher publisher,
    TimeProvider time,
    ILogger<SagaAdministration<TDbContext>> logger)
    : ISagaAdministration
    where TDbContext : DbContext
{
    private const int TransitionsShown = 100;

    public async Task<IReadOnlyList<SagaSummary>> ListAsync(SagaFilter filter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var sagas = context.Set<SagaInstance>().AsNoTracking();
        if (!filter.IncludeFinished)
            sagas = sagas.Where(saga => !saga.IsFinished);
        if (filter.Saga is { } name)
            sagas = sagas.Where(saga => saga.SagaType == name);
        if (filter.State is { } state)
            sagas = sagas.Where(saga => saga.State == state);
        if (filter.IdleFor is { } idleFor)
        {
            var now = time.GetUtcNow().UtcDateTime;
            var idleSince = idleFor >= now - DateTime.MinValue ? DateTime.MinValue : now - idleFor;
            sagas = sagas.Where(saga => saga.UpdatedOnUtc <= idleSince);
        }

        return await sagas
            .OrderBy(saga => saga.UpdatedOnUtc)
            .Take(Math.Clamp(filter.Take, 1, ISagaAdministration.MaxTake))
            .Select(saga => new SagaSummary(
                saga.Id,
                saga.SagaType,
                saga.State,
                saga.IsFinished,
                saga.CreatedOnUtc,
                saga.StateEnteredOnUtc,
                saga.UpdatedOnUtc,
                saga.FinishedOnUtc,
                saga.StoppedOnUtc,
                context.Set<SagaRequest>().Count(request => request.SagaId == saga.Id)))
            .ToListAsync(cancellationToken);
    }

    public async Task<Result<SagaDetails>> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var saga = await context.Set<SagaInstance>().AsNoTracking()
            .FirstOrDefaultAsync(instance => instance.Id == id, cancellationToken);
        if (saga is null)
            return SagaAdministrationErrors.NotFound(id);

        var requests = await context.Set<SagaRequest>().AsNoTracking()
            .Where(request => request.SagaId == id)
            .GroupBy(request => request.Kind)
            .Select(kind => new SagaRequestsView(
                kind.Key,
                kind.Count(),
                kind.Min(request => request.SentOnUtc),
                kind.Min(request => request.DeadlineOnUtc)))
            .ToListAsync(cancellationToken);
        var transitions = await context.Set<SagaTransition>().AsNoTracking()
            .Where(transition => transition.SagaId == id)
            .OrderByDescending(transition => transition.Id)
            .Take(TransitionsShown)
            .Select(transition => new SagaTransitionView(
                transition.FromState,
                transition.ToState,
                transition.Message,
                transition.Finished,
                transition.OccurredOnUtc))
            .ToListAsync(cancellationToken);

        var timeouts = await TimeoutsAsync(id, cancellationToken);
        return new SagaDetails(
            Summary(saga, requests.Sum(kind => kind.Count)),
            await DataAsync(saga, cancellationToken),
            [.. timeouts.Select(timeout => new SagaTimeoutView(timeout.Name, timeout.DueOnUtc))],
            requests,
            transitions);
    }

    // Saga data that reacts to a stop or resume (AggregateSagaData) is loaded, tracked, as stored: what it raises is
    // saved with the stop.
    private async Task TellDataAsync(SagaInstance saga, Action<ISagaLifecycle> tell, CancellationToken cancellationToken)
    {
        if (registry.Named(saga.SagaType) is not { } type || !typeof(ISagaLifecycle).IsAssignableFrom(type.DataType))
            return;
        var loaded = await SagaRows.LoadAsync(context, type, saga, stateMustRead: false, cancellationToken, dataMustExist: false);
        if (!SagaRows.StateRead(loaded, saga))
        {
            // Its state no longer reads (or its data is gone): the data would see a state it isn't in, so it isn't told.
            LogNotTold(saga.SagaType, saga.Id, saga.State);
            return;
        }
        tell((ISagaLifecycle)loaded.Data!);
    }

    public async Task<Result<SagaSummary>> StopAsync(Guid id, string reason, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return SagaAdministrationErrors.NoReason;
        var because = reason.Trim();
        if (because.Length > ISagaAdministration.MaxReasonLength)
            return SagaAdministrationErrors.ReasonTooLong;

        var saga = await context.Set<SagaInstance>().FirstOrDefaultAsync(instance => instance.Id == id, cancellationToken);
        if (saga is null)
            return SagaAdministrationErrors.NotFound(id);
        if (saga.IsFinished)
            return SagaAdministrationErrors.Finished(id);

        var now = time.GetUtcNow().UtcDateTime;
        var timeouts = (await TimeoutsAsync(id, cancellationToken)).Select(timeout => timeout.Ticket).ToList();
        BumpRevision(saga);
        saga.IsFinished = true;
        saga.FinishedOnUtc = now;
        saga.StoppedOnUtc = now;
        saga.UpdatedOnUtc = now;
        AddTransition(saga, "Stopped: " + because, finished: true, now);
        await TellDataAsync(saga, data => data.OnStopped(because, now), cancellationToken);
        await publisher.Publish(
            new SagaStopped(saga.Id, saga.SagaType, saga.State, because, await CorrelationsAsync(id, cancellationToken)),
            cancellationToken);

        var saved = await SaveAsync(
            id,
            token => context.Set<OutboxMessage>()
                .Where(message => timeouts.Contains(message.Id) && message.ProcessedOnUtc == null)
                .ExecuteUpdateAsync(set => set.SetProperty(message => message.ProcessedOnUtc, now), token),
            cancellationToken);
        if (saved.IsFailure)
            return saved.Errors;

        LogStopped(saga.SagaType, saga.Id, saga.State, because);
        return Summary(saga, await PendingRequestsAsync(id, cancellationToken));
    }

    public async Task<Result<SagaSummary>> ResumeAsync(Guid id, string reason, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return SagaAdministrationErrors.NoReason;
        var because = reason.Trim();
        if (because.Length > ISagaAdministration.MaxReasonLength)
            return SagaAdministrationErrors.ReasonTooLong;

        var saga = await context.Set<SagaInstance>().FirstOrDefaultAsync(instance => instance.Id == id, cancellationToken);
        if (saga is null)
            return SagaAdministrationErrors.NotFound(id);
        if (saga.StoppedOnUtc is null)
            return SagaAdministrationErrors.NotStopped(id);
        if (registry.Named(saga.SagaType) is not { } type || !SagaRows.IsKnownState(type.StateType, saga.State))
            return SagaAdministrationErrors.UnknownState(id, saga.SagaType, saga.State);

        var timeouts = await TimeoutsAsync(id, cancellationToken);
        var ids = timeouts.Select(timeout => timeout.Ticket).ToList();
        var stored = await context.Set<OutboxMessage>()
            .Where(message => ids.Contains(message.Id))
            .Select(message => message.Id)
            .ToListAsync(cancellationToken);
        var gone = timeouts.Where(timeout => !stored.Contains(timeout.Ticket)).Select(timeout => timeout.Name).ToList();
        if (gone.Count > 0)
            return SagaAdministrationErrors.TimeoutsGone(id, gone);

        var now = time.GetUtcNow().UtcDateTime;
        BumpRevision(saga);
        saga.IsFinished = false;
        saga.FinishedOnUtc = null;
        saga.StoppedOnUtc = null;
        saga.UpdatedOnUtc = now;
        AddTransition(saga, "Resumed: " + because, finished: false, now);
        await TellDataAsync(saga, data => data.OnResumed(because, now), cancellationToken);
        await publisher.Publish(
            new SagaResumed(saga.Id, saga.SagaType, saga.State, because, await CorrelationsAsync(id, cancellationToken)),
            cancellationToken);

        var saved = await SaveAsync(
            id,
            async token =>
            {
                // Each held-back timeout goes out at its time, or at once when that has passed.
                foreach (var timeout in timeouts)
                {
                    var at = timeout.DueOnUtc > now ? timeout.DueOnUtc : now;
                    await context.Set<OutboxMessage>()
                        .Where(message => message.Id == timeout.Ticket && message.ProcessedOnUtc != null)
                        .ExecuteUpdateAsync(
                            set => set
                                .SetProperty(message => message.ProcessedOnUtc, (DateTime?)null)
                                .SetProperty(message => message.Error, (string?)null)
                                .SetProperty(message => message.RetryCount, 0)
                                .SetProperty(message => message.NextAttemptOnUtc, at),
                            token);
                }

                // Lost again after the resume, a timeout gets the monitor's re-sends afresh.
                await context.Set<SagaTimeout>()
                    .Where(timeout => timeout.SagaId == id)
                    .ExecuteUpdateAsync(set => set.SetProperty(timeout => timeout.Redeliveries, 0), token);
            },
            cancellationToken);
        if (saved.IsFailure)
            return saved.Errors;

        LogResumed(saga.SagaType, saga.Id, saga.State, because);
        return Summary(saga, await PendingRequestsAsync(id, cancellationToken));
    }

    // The saga's row, its transition and what the notification's handlers changed, then the outbox: one transaction.
    private async Task<Result> SaveAsync(Guid id, Func<CancellationToken, Task> outbox, CancellationToken cancellationToken)
    {
        using var unitOfWork = new UnitOfWork<TDbContext>(context);
        try
        {
            await unitOfWork.ExecuteInTransactionAsync(
                async token =>
                {
                    await context.SaveChangesAsync(token);
                    await outbox(token);
                },
                cancellationToken: cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            context.ChangeTracker.Clear();
            return SagaAdministrationErrors.ChangedMeanwhile(id);
        }
    }

    // The update matches only the row as read (its revision is EF's concurrency token): a message saved meanwhile wins.
    private void BumpRevision(SagaInstance saga)
    {
        context.Entry(saga).Property(instance => instance.Revision).OriginalValue = saga.Revision;
        saga.Revision++;
    }

    private void AddTransition(SagaInstance saga, string message, bool finished, DateTime now)
        => context.Add(new SagaTransition
        {
            SagaId = saga.Id,
            SagaType = saga.SagaType,
            FromState = saga.State,
            ToState = saga.State,
            Message = message,
            Finished = finished,
            OccurredOnUtc = now,
        });

    private async Task<IReadOnlyDictionary<string, string>> CorrelationsAsync(Guid id, CancellationToken cancellationToken)
        => await context.Set<SagaCorrelation>().AsNoTracking()
            .Where(correlation => correlation.SagaId == id)
            .ToDictionaryAsync(correlation => correlation.Property, correlation => correlation.Value, StringComparer.Ordinal, cancellationToken);

    private Task<List<SagaTimeout>> TimeoutsAsync(Guid id, CancellationToken cancellationToken)
        => context.Set<SagaTimeout>().AsNoTracking()
            .Where(timeout => timeout.SagaId == id)
            .OrderBy(timeout => timeout.DueOnUtc)
            .ToListAsync(cancellationToken);

    // The saga's data as JSON, from its own row with what the saga tables keep restored (a state it no longer has left as
    // its default; the summary says it). An empty object for a saga this service no longer registers.
    private async Task<JsonElement> DataAsync(SagaInstance saga, CancellationToken cancellationToken)
    {
        if (registry.Named(saga.SagaType) is not { } type)
            return JsonElement.Parse("{}");
        var loaded = await SagaRows.LoadAsync(context, type, saga, stateMustRead: false, cancellationToken, dataMustExist: false);
        if (loaded.Data is not { } data)
            return JsonElement.Parse("{}");
        context.Entry(data).State = EntityState.Detached;
        return SagaDataJson.ToElement(data);
    }

    private Task<int> PendingRequestsAsync(Guid id, CancellationToken cancellationToken)
        => context.Set<SagaRequest>().CountAsync(request => request.SagaId == id, cancellationToken);

    private static SagaSummary Summary(SagaInstance saga, int pendingRequests)
        => new(
            saga.Id,
            saga.SagaType,
            saga.State,
            saga.IsFinished,
            saga.CreatedOnUtc,
            saga.StateEnteredOnUtc,
            saga.UpdatedOnUtc,
            saga.FinishedOnUtc,
            saga.StoppedOnUtc,
            pendingRequests);

    [LoggerMessage(Level = LogLevel.Information, Message = "Saga {Saga} {SagaId} was stopped in {State}: {Reason}")]
    private partial void LogStopped(string saga, Guid sagaId, string state, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Saga {Saga} {SagaId} was resumed in {State}: {Reason}")]
    private partial void LogResumed(string saga, Guid sagaId, string state, string reason);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Saga {Saga} {SagaId} is in {State}, which its data can't read (or its data is gone): its data isn't told of the stop or resume")]
    private partial void LogNotTold(string saga, Guid sagaId, string state);
}

/// <summary>Why <see cref="ISagaAdministration"/> refused.</summary>
internal static class SagaAdministrationErrors
{
    public static readonly Error NoReason = Error.Validation("Saga.NoReason", "A saga is stopped or resumed with a reason.");

    public static readonly Error ReasonTooLong = Error.Validation(
        "Saga.ReasonTooLong",
        $"A reason is at most {ISagaAdministration.MaxReasonLength} characters.");

    public static Error NotFound(Guid id)
        => Error.NotFound("Saga.NotFound", $"No saga has the id {id}.");

    public static Error Finished(Guid id)
        => Error.Conflict("Saga.Finished", $"Saga {id} has finished already.");

    public static Error NotStopped(Guid id)
        => Error.Conflict("Saga.NotStopped", $"Saga {id} wasn't stopped: only a stopped saga is resumed (one that finished by itself isn't).");

    public static Error UnknownState(Guid id, string saga, string state)
        => Error.Conflict("Saga.UnknownState", $"Saga {id} ({saga}) is in '{state}', which this service's state machine doesn't have: it can't be resumed here.");

    public static Error TimeoutsGone(Guid id, IReadOnlyList<string> names)
        => Error.Conflict(
            "Saga.TimeoutsGone",
            $"Saga {id}'s timeouts {string.Join(", ", names)} can no longer be sent (the outbox cleaned their messages up): it can't be resumed.");

    public static Error ChangedMeanwhile(Guid id)
        => Error.Conflict("Saga.ChangedMeanwhile", $"Saga {id} changed meanwhile; look at it again, then try again.");
}
