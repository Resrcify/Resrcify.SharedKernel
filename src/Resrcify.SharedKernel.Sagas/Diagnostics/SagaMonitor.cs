using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Resrcify.SharedKernel.Sagas.Runtime;
using Resrcify.SharedKernel.Sagas.Storage;
using Resrcify.SharedKernel.UnitOfWork.Outbox;

namespace Resrcify.SharedKernel.Sagas.Diagnostics;

/// <summary>
/// Counts <typeparamref name="TDbContext"/>'s sagas every <see cref="SagaOptions.MonitorInterval"/> (per state, and the
/// stuck ones: the gauges and the health check read the last count), sends again the timeouts that went out and were
/// never taken (<see cref="SagaOptions.RedeliverTimeoutsAfter"/>), and deletes the finished ones past
/// <see cref="SagaOptions.RetainFinishedFor"/> every <see cref="SagaOptions.RetentionInterval"/>. A failed round is
/// logged and tried again next time; the count is recorded only for a round whose redelivery went through.
/// </summary>
internal sealed partial class SagaMonitor<TDbContext>(
    IServiceScopeFactory scopeFactory,
    SagaTypeRegistry registry,
    SagaOptions options,
    TimeProvider time,
    ILogger<SagaMonitor<TDbContext>> logger)
    : BackgroundService
    where TDbContext : DbContext
{
    private static readonly string ContextName = typeof(TDbContext).Name;

    private SagaCensus? _census;
    private DateTime _nextRetention = DateTime.MinValue;

    /// <summary>The last count, or <see langword="null"/> before the first.</summary>
    public SagaCensus? Census => Volatile.Read(ref _census);

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        SagaDiagnostics.RegisterCensus(ContextName, () => Census);
        return base.StartAsync(cancellationToken);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        SagaDiagnostics.UnregisterCensus(ContextName);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.MonitorInterval, time);
        do
        {
            await RunRoundAsync(stoppingToken);
        }
        while (await NextTickAsync(timer, stoppingToken));
    }

    /// <summary>One round: the count, and the retention when it is due. Internal for the tests.</summary>
    internal async Task RunRoundAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<TDbContext>();
            var now = time.GetUtcNow().UtcDateTime;
            var census = await CountAsync(context, now, cancellationToken);
            await RedeliverLostTimeoutsAsync(context, now, cancellationToken);
            // Recorded only once the round's lost timeouts went out again: a round failing there ages the count, which
            // the health check reports as it reports a monitor that stopped.
            Volatile.Write(ref _census, census);
            if (now >= _nextRetention)
            {
                await DeleteFinishedAsync(context, now, cancellationToken);
                _nextRetention = now + options.RetentionInterval;
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            LogRoundFailed(logger, ContextName, exception);
        }
    }

    private async Task<SagaCensus> CountAsync(TDbContext context, DateTime now, CancellationToken cancellationToken)
    {
        var instances = await context.Set<SagaInstance>()
            .Where(saga => !saga.IsFinished)
            .GroupBy(saga => new { saga.SagaType, saga.State })
            .Select(group => new { group.Key.SagaType, group.Key.State, Count = group.LongCount() })
            .ToListAsync(cancellationToken);

        var stuck = new List<SagaCensus.StuckCount>();
        foreach (var saga in registry.All)
        {
            var quietSince = now - (saga.StuckAfter ?? options.StuckAfter);
            var count = await context.Set<SagaInstance>()
                .LongCountAsync(
                    instance => instance.SagaType == saga.Name && !instance.IsFinished && instance.UpdatedOnUtc < quietSince,
                    cancellationToken);
            stuck.Add(new SagaCensus.StuckCount(saga.Name, count));
        }

        return new SagaCensus(
            [.. instances.Select(entry => new SagaCensus.StateCount(entry.SagaType, entry.State, entry.Count))],
            stuck,
            now);
    }

    // The timeouts that went out and were never taken (see SagaOptions.RedeliverTimeoutsAfter), sent again: their outbox
    // message is due again now, with its tries reset. Only a saga quiet that long can hold one (taking a timeout saves
    // the saga), and only a timeout its saga still holds (the same ticket) is one.
    private async Task RedeliverLostTimeoutsAsync(TDbContext context, DateTime now, CancellationToken cancellationToken)
    {
        var lostBefore = now - options.RedeliverTimeoutsAfter;
        // Only the registered sagas' (a saga renamed or removed has no handler for its timeouts), and only up to the cap.
        var sagas = registry.All.Select(saga => saga.Name).ToList();
        var held = await context.Set<SagaTimeout>()
            .Where(timeout => timeout.DueOnUtc < lostBefore && timeout.Redeliveries < options.MaxTimeoutRedeliveries)
            .Join(
                context.Set<SagaInstance>().Where(saga => !saga.IsFinished && saga.UpdatedOnUtc < lostBefore && sagas.Contains(saga.SagaType)),
                timeout => timeout.SagaId,
                saga => saga.Id,
                (timeout, saga) => new { timeout.Ticket, saga.SagaType, timeout.SagaId, timeout.Name, timeout.DueOnUtc, timeout.Redeliveries })
            .ToListAsync(cancellationToken);
        if (held.Count == 0)
            return;
        var overdue = held.ToDictionary(
            timeout => timeout.Ticket,
            timeout => (timeout.SagaType, timeout.SagaId, timeout.Name, timeout.DueOnUtc, timeout.Redeliveries));

        var ids = overdue.Keys.ToList();
        var lost = await context.Set<OutboxMessage>()
            .Where(message => ids.Contains(message.Id) && message.ProcessedOnUtc != null)
            .Select(message => message.Id)
            .ToListAsync(cancellationToken);
        if (lost.Count == 0)
            return;

        await context.Set<OutboxMessage>()
            .Where(message => lost.Contains(message.Id))
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(message => message.ProcessedOnUtc, (DateTime?)null)
                    .SetProperty(message => message.Error, (string?)null)
                    .SetProperty(message => message.RetryCount, 0)
                    .SetProperty(message => message.NextAttemptOnUtc, now),
                cancellationToken);
        await context.Set<SagaTimeout>()
            .Where(timeout => lost.Contains(timeout.Ticket))
            .ExecuteUpdateAsync(set => set.SetProperty(timeout => timeout.Redeliveries, timeout => timeout.Redeliveries + 1), cancellationToken);
        foreach (var id in lost)
        {
            var (sagaType, sagaId, name, due, redeliveries) = overdue[id];
            LogRedelivered(logger, sagaType, sagaId, name, due);
            if (redeliveries + 1 >= options.MaxTimeoutRedeliveries)
                LogGaveUp(logger, sagaType, sagaId, name, redeliveries + 1);
        }
    }

    // Deleted in the database; its transitions, correlations and requests go with it (ON DELETE CASCADE).
    private async Task DeleteFinishedAsync(TDbContext context, DateTime now, CancellationToken cancellationToken)
    {
        var finishedBefore = now - options.RetainFinishedFor;
        var deleted = await context.Set<SagaInstance>()
            // A stopped saga isn't (an operator stopped it, so it stays: its correlation keeps a new one from starting).
            .Where(saga => saga.IsFinished && saga.StoppedOnUtc == null && saga.FinishedOnUtc < finishedBefore)
            .ExecuteDeleteAsync(cancellationToken);
        if (deleted > 0)
            LogDeleted(logger, deleted, ContextName, options.RetainFinishedFor.TotalDays);
    }

    private static async Task<bool> NextTickAsync(PeriodicTimer timer, CancellationToken stoppingToken)
    {
        try
        {
            return await timer.WaitForNextTickAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not count or clean up the sagas of {Context}; trying again next round")]
    private static partial void LogRoundFailed(ILogger logger, string context, Exception exception);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Saga {SagaType} {SagaId}'s timeout {Timeout}, due {DueOnUtc:u}, went out and was never taken: sent again")]
    private static partial void LogRedelivered(ILogger logger, string sagaType, Guid sagaId, string timeout, DateTime dueOnUtc);

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Saga {SagaType} {SagaId}'s timeout {Timeout} was sent again {Times} times and never taken: it isn't sent again; the saga is left to the stuck count (stop it, or fix what fails it and resume)")]
    private static partial void LogGaveUp(ILogger logger, string sagaType, Guid sagaId, string timeout, int times);

    [LoggerMessage(Level = LogLevel.Information, Message = "Deleted {Count} sagas of {Context} finished more than {Days} days ago")]
    private static partial void LogDeleted(ILogger logger, int count, string context, double days);
}
