using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Resrcify.SharedKernel.UnitOfWork.Outbox;

namespace Resrcify.SharedKernel.UnitOfWork.BackgroundJobs;

/// <summary>How the backlog of <typeparamref name="TDbContext"/>'s outbox is measured.</summary>
/// <param name="RetryLimit">
/// The most tries a regular message gets (<see cref="OutboxRetryLimits.ReadLimit"/>, the higher of
/// <c>Retries</c>' and <c>TransientRetries</c>' attempts): one under it still waits. A lane message gets its lane's.
/// </param>
/// <param name="Interval">How often the backlog is measured.</param>
internal sealed record OutboxBacklogSettings<TDbContext>(int RetryLimit, TimeSpan Interval)
    where TDbContext : DbContext
{
    /// <summary>The DbContext these settings belong to (the type parameter keys them in DI).</summary>
    public static Type DbContextType => typeof(TDbContext);
}

/// <summary>
/// Measures the outbox's backlog every <see cref="OutboxBacklogSettings{TDbContext}.Interval"/>: how many messages
/// wait, how many gave up, and how long the oldest waiting one has waited. The gauges and the health check read the
/// last measurement, so neither queries the database itself.
/// </summary>
internal sealed partial class OutboxBacklogMonitor<TDbContext>(
    IServiceScopeFactory scopeFactory,
    OutboxBacklogSettings<TDbContext> settings,
    ILogger<OutboxBacklogMonitor<TDbContext>> logger,
    TimeProvider timeProvider)
    : BackgroundService
    where TDbContext : DbContext
{
    private readonly TimeProvider _time = timeProvider;
    private OutboxBacklog? _latest;
    private StrongBox<DateTimeOffset>? _startedAt;

    /// <summary>The last measurement; <see langword="null"/> until the first one.</summary>
    public OutboxBacklog? Latest => Volatile.Read(ref _latest);

    /// <summary>When the monitor started measuring; <see langword="null"/> before it has.</summary>
    public DateTimeOffset? StartedAt => Volatile.Read(ref _startedAt)?.Value;

    /// <summary>How often the backlog is measured.</summary>
    public TimeSpan Interval => settings.Interval;

    // Noted as the host starts it (ExecuteAsync runs on a thread of its own), so a health check right after start-up
    // already knows when measuring began.
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        Volatile.Write(ref _startedAt, new StrongBox<DateTimeOffset>(_time.GetUtcNow()));
        return base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var context = typeof(TDbContext).Name;
        OutboxDiagnostics.TrackBacklog(context, () => Latest);
        using var timer = new PeriodicTimer(settings.Interval, _time);
        try
        {
            do
            {
                await MeasureOnceAsync(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
        finally
        {
            OutboxDiagnostics.StopTrackingBacklog(context);
        }
    }

    /// <summary>Measures the backlog once; a failure is logged and the last measurement kept (it goes stale).</summary>
    internal async Task MeasureOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            Volatile.Write(ref _latest, await MeasureAsync(cancellationToken));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            LogMeasureFailed(exception, typeof(TDbContext).Name);
        }
    }

    private async Task<OutboxBacklog> MeasureAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var laneTypes = provider.GetService<OutboxLaneRegistry>()?.LaneEventTypes ?? [];
        // The higher of a lane's two limits: a message retrying transiently past MaxRetryCount still waits.
        var laneRetryLimit = provider.GetService<OutboxLaneSettings<TDbContext>>()?.RetryLimits.ReadLimit
            ?? settings.RetryLimit;

        var dbContext = provider.GetRequiredService<TDbContext>();
        // One snapshot for the four counts: read one after another without it, a message saved or processed between two
        // of them made the given-up count off by it (even negative). Under the execution strategy, so a retrying one
        // (which refuses a transaction begun outside it) works.
        return await dbContext.Database
            .CreateExecutionStrategy()
            .ExecuteAsync(
                async token =>
                {
                    await using var snapshot = await dbContext.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
                    var backlog = await CountAsync(dbContext, laneTypes, laneRetryLimit, token);
                    await snapshot.CommitAsync(token);
                    return backlog;
                },
                cancellationToken);
    }

    private async Task<OutboxBacklog> CountAsync(
        TDbContext dbContext,
        IReadOnlyList<string> laneTypes,
        int laneRetryLimit,
        CancellationToken cancellationToken)
    {
        var retryLimit = settings.RetryLimit;
        var messages = dbContext
            .Set<OutboxMessage>()
            .AsNoTracking();
        var unprocessed = messages.Where(m => m.ProcessedOnUtc == null);
        // A lane's message is tried as often as its lane allows, any other as often as the regular job does.
        var waiting = unprocessed.Where(m => laneTypes.Contains(m.Type)
            ? m.RetryCount < laneRetryLimit
            : m.RetryCount < retryLimit);
        // Marked when its last try failed (an equality seek on the processed index).
        var givenUp = messages.Where(m => m.ProcessedOnUtc == OutboxMessage.GivenUpProcessedOnUtc);

        var now = _time.GetUtcNow();
        var nowUtc = now.UtcDateTime;
        // A message written to go out later (a saga's timeout: never tried, its NextAttemptOnUtc ahead) is scheduled,
        // not waiting: a timeout due in a week isn't a backlog. Once due it waits from its due time, not from when it was
        // written. A message tried before waits from when it occurred, its later try included. Also reads the
        // NextAttemptOnUtc column: an outbox table not migrated to it fails the measurement (and the health check says
        // so) instead of only every lane's poll failing.
        var scheduled = waiting.Where(m => m.RetryCount == 0 && m.NextAttemptOnUtc > nowUtc);
        var due = waiting.Where(m => !(m.RetryCount == 0 && m.NextAttemptOnUtc > nowUtc));

        var waitingCount = await due.LongCountAsync(cancellationToken);
        var scheduledCount = await scheduled.LongCountAsync(cancellationToken);
        var unprocessedCount = await unprocessed.LongCountAsync(cancellationToken);
        var givenUpCount = await givenUp.LongCountAsync(cancellationToken);
        var oldestWaitingSinceUtc = await due.MinAsync(
            m => (DateTime?)(m.RetryCount == 0 && m.NextAttemptOnUtc != null && m.NextAttemptOnUtc > m.OccurredOnUtc
                ? m.NextAttemptOnUtc.Value
                : m.OccurredOnUtc),
            cancellationToken);
        var laterTryCount = await due.LongCountAsync(m => m.NextAttemptOnUtc > nowUtc, cancellationToken);

        var oldestAge = oldestWaitingSinceUtc is { } since
            ? nowUtc - DateTime.SpecifyKind(since, DateTimeKind.Utc)
            : TimeSpan.Zero;
        // Also given up: unprocessed messages out of tries but not marked (they gave up before the marker existed,
        // or the retry limit was lowered since).
        return new OutboxBacklog(
            waitingCount,
            Math.Max(0, givenUpCount + unprocessedCount - waitingCount - scheduledCount),
            oldestAge > TimeSpan.Zero ? oldestAge : TimeSpan.Zero,
            now,
            laterTryCount,
            scheduledCount);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not measure the {DbContext} outbox's backlog; the last measurement goes stale")]
    private partial void LogMeasureFailed(Exception exception, string dbContext);
}
