using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Quartz;
using Resrcify.SharedKernel.IntegrationTesting.Waiting;
using Resrcify.SharedKernel.UnitOfWork.BackgroundJobs;

namespace Resrcify.SharedKernel.IntegrationTesting.Jobs;

/// <summary>
/// Runs one of a host's jobs now, through its own Quartz scheduler (its listeners, its no-overlap rule), and waits until
/// that run is completely over: the run carries an id in its data, its outcome is heard as a job listener, and the run
/// counts as over when its trigger completes, which Quartz tells the trigger listeners only after every job listener has
/// run. A paused job (<c>PauseCommandJob</c>, <c>PauseAllJobs</c>) runs too: pausing holds its schedule (and, with
/// <c>PauseAllJobs</c>, the runs the service asks for itself), not a run the test asks for here.
/// </summary>
/// <remarks>
/// A run that throws, or that a listener vetoes, fails the wait with its reason; only a hang ends it otherwise
/// (<see cref="HangGuard"/>). A command job whose command returned a failed <c>Result</c> has run: what it did is read
/// from the state, or from the requests the host handled (<c>RecordHandledRequests</c>).
/// </remarks>
/// <example>
/// <code>
/// var runs = await JobRuns.ListenToAsync(host.Services);
/// await runs.RunCommandJobAsync&lt;UpdateGuildsCommand&gt;();
/// </code>
/// </example>
public sealed class JobRuns
    : IJobListener,
    ITriggerListener
{
    private const string RunIdKey = "Resrcify.IntegrationTesting.JobRunId";

    private readonly ConcurrentDictionary<string, Run> _runs = new(StringComparer.Ordinal);

    private readonly IScheduler _scheduler;

    private JobRuns(IScheduler scheduler)
        => _scheduler = scheduler;

    /// <summary>The listeners' name, unique to this instance.</summary>
    public string Name { get; } = $"{nameof(JobRuns)}-{Guid.NewGuid():N}";

    /// <summary>Listens to every job and trigger of <paramref name="scheduler"/>, for as long as it runs.</summary>
    public static JobRuns ListenTo(IScheduler scheduler)
    {
        ArgumentNullException.ThrowIfNull(scheduler);
        var runs = new JobRuns(scheduler);
        scheduler.ListenerManager.AddJobListener(runs);
        scheduler.ListenerManager.AddTriggerListener(runs);
        return runs;
    }

    /// <summary>Listens to the scheduler of the host whose services <paramref name="services"/> are.</summary>
    public static async Task<JobRuns> ListenToAsync(
        IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        var scheduler = await services
            .GetRequiredService<ISchedulerFactory>()
            .GetScheduler(cancellationToken);
        return ListenTo(scheduler);
    }

    /// <summary>Runs the command job sending <typeparamref name="TCommand"/> once, and waits until that run is over.</summary>
    public Task RunCommandJobAsync<TCommand>(CancellationToken cancellationToken = default)
        => RunAsync(IntervalJobSetup.CommandJobKeyFor<TCommand>(), cancellationToken);

    /// <summary>
    /// Runs the command job sending <typeparamref name="TCommand"/> returning <typeparamref name="TResponse"/> once, and
    /// waits until that run is over.
    /// </summary>
    public Task RunCommandJobAsync<TCommand, TResponse>(CancellationToken cancellationToken = default)
        => RunAsync(IntervalJobSetup.CommandJobKeyFor<TCommand, TResponse>(), cancellationToken);

    /// <summary>Runs the job <typeparamref name="TJob"/> once, and waits until that run is over.</summary>
    public Task RunJobAsync<TJob>(CancellationToken cancellationToken = default)
        where TJob : IJob
        => RunAsync(IntervalJobSetup.JobKeyFor<TJob>(), cancellationToken);

    /// <summary>Runs the job <paramref name="job"/> once, and waits until that run is over.</summary>
    /// <exception cref="InvalidOperationException">The scheduler has no such job, or the run threw or was vetoed.</exception>
    public async Task RunAsync(
        JobKey job,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (!await _scheduler.Exists(job, cancellationToken))
            throw new InvalidOperationException($"The scheduler has no job {job} to run.");

        var runId = Guid.NewGuid().ToString("N");
        var run = _runs.GetOrAdd(runId, _ => new Run());
        try
        {
            await _scheduler.TriggerJob(job, new JobDataMap { [RunIdKey] = runId }, cancellationToken);
            await ResumeIfHeldAsync(job, runId, cancellationToken);
            var failure = await HangGuard.AwaitAsync(
                run.Over.Task.WaitAsync(cancellationToken),
                $"the run of the job {job} to be over");
            if (failure is not null)
                throw new InvalidOperationException($"The job {job} failed: {failure}");
        }
        finally
        {
            _runs.TryRemove(runId, out _);
        }
    }

    // A host that paused all its jobs (PauseAllJobs) stores this run's trigger paused, as any trigger added to it: the
    // run asked for is let go. A trigger that wasn't held may have fired and gone already; there is nothing to let go.
    private async Task ResumeIfHeldAsync(
        JobKey job,
        string runId,
        CancellationToken cancellationToken)
    {
        foreach (var trigger in await _scheduler.GetTriggersOfJob(job, cancellationToken))
        {
            if (!trigger.JobDataMap.TryGetString(RunIdKey, out var triggerRunId)
                || !string.Equals(triggerRunId, runId, StringComparison.Ordinal))
                continue;

            var state = await _scheduler.GetTriggerState(trigger.Key, cancellationToken);
            if (state == TriggerState.Paused)
                await _scheduler.ResumeTrigger(trigger.Key, cancellationToken);
        }
    }

    ValueTask IJobListener.JobToBeExecuted(
        IJobExecutionContext context,
        CancellationToken cancellationToken)
        => ValueTask.CompletedTask;

    ValueTask IJobListener.JobExecutionVetoed(
        IJobExecutionContext context,
        CancellationToken cancellationToken)
    {
        if (RunOf(context) is { } run)
            run.Over.TrySetResult("the run was vetoed");
        return ValueTask.CompletedTask;
    }

    ValueTask IJobListener.JobWasExecuted(
        IJobExecutionContext context,
        JobExecutionException? jobException,
        CancellationToken cancellationToken)
    {
        if (RunOf(context) is { } run)
            run.Failure = jobException?.ToString();
        return ValueTask.CompletedTask;
    }

    ValueTask ITriggerListener.TriggerFired(
        ITrigger trigger,
        IJobExecutionContext context,
        CancellationToken cancellationToken)
        => ValueTask.CompletedTask;

    ValueTask<bool> ITriggerListener.VetoJobExecution(
        ITrigger trigger,
        IJobExecutionContext context,
        CancellationToken cancellationToken)
        => ValueTask.FromResult(false);

    ValueTask ITriggerListener.TriggerMisfired(
        ITrigger trigger,
        IScheduler scheduler,
        CancellationToken cancellationToken)
        => ValueTask.CompletedTask;

    ValueTask ITriggerListener.TriggerComplete(
        ITrigger trigger,
        IJobExecutionContext context,
        SchedulerInstruction triggerInstructionCode,
        CancellationToken cancellationToken)
    {
        if (RunOf(context) is { } run)
            run.Over.TrySetResult(run.Failure);
        return ValueTask.CompletedTask;
    }

    private Run? RunOf(IJobExecutionContext context)
        => context.MergedJobDataMap.TryGetString(RunIdKey, out var runId)
            && runId is not null
            && _runs.TryGetValue(runId, out var run)
                ? run
                : null;

    private sealed class Run
    {
        public TaskCompletionSource<string?> Over { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string? Failure { get; set; }
    }
}
