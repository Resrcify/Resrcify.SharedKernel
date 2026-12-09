using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Quartz;

namespace Resrcify.SharedKernel.IntegrationTesting.Jobs;

/// <summary>
/// The jobs a test host pauses before its scheduler starts (<c>PauseCommandJob</c>, <c>PauseJob</c>), or all of them
/// (<c>PauseAllJobs</c>).
/// </summary>
internal sealed class PausedJobsOptions
{
    public List<JobKey> Jobs { get; } = [];

    public bool AllJobs { get; set; }
}

/// <summary>
/// Pauses the jobs of <see cref="PausedJobsOptions"/> before the host's scheduler starts, so none of them fires inside a
/// test host on its own schedule, whenever the host starts; the test runs them itself (<see cref="JobRuns"/>).
/// </summary>
/// <remarks>
/// A hosted service added after the service's own registrations starts after Quartz's hosted service, which starts the
/// scheduler only once the application has started (<c>AwaitApplicationStarted</c>, Quartz's default): the pause comes
/// first, every time. It refuses a scheduler that has started already (a job could have fired), and a job the scheduler
/// doesn't have (a renamed job would otherwise be left running, silently).
/// <para>
/// Pausing a job pauses the triggers it has. Pausing all jobs pauses their groups as well: every trigger group the
/// scheduler has, the default one (where a <c>TriggerJob</c> run's trigger goes) and every job group. A trigger added
/// later to any of them, a one-off run an outbox wake-up asks for say, is stored paused and never fires.
/// </para>
/// </remarks>
internal sealed class PausedJobs(
    ISchedulerFactory schedulers,
    IOptions<PausedJobsOptions> options)
    : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var jobs = options.Value.Jobs.Distinct().ToList();
        var allJobs = options.Value.AllJobs;
        if (jobs.Count == 0 && !allJobs)
            return;

        var scheduler = await schedulers.GetScheduler(cancellationToken);
        if (scheduler.Status != SchedulerStatus.Created)
            throw new InvalidOperationException(
                $"The scheduler is {scheduler.Status} before {Paused(jobs, allJobs)} could be paused: they could have fired "
                + "already. Pause them from a host whose scheduler waits for the application to start (Quartz's default).");

        foreach (var job in jobs)
        {
            if (!await scheduler.Exists(job, cancellationToken))
                throw new InvalidOperationException(
                    $"The scheduler has no job {job} to pause: is it scheduled under another key, or not at all?");

            await scheduler.PauseJob(job, cancellationToken);
        }

        if (allJobs)
            await PauseAllAsync(scheduler, cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken)
        => Task.CompletedTask;

    private static async Task PauseAllAsync(
        IScheduler scheduler,
        CancellationToken cancellationToken)
    {
        await scheduler.PauseAll(cancellationToken);
        await scheduler.PauseTriggerGroups(GroupMatcher<TriggerKey>.GroupEquals(TriggerKey.DefaultGroup), cancellationToken);
        await scheduler.PauseJobGroups(GroupMatcher<JobKey>.AnyGroup(), cancellationToken);
    }

    private static string Paused(
        List<JobKey> jobs,
        bool allJobs)
        => allJobs
            ? "all jobs"
            : string.Join(", ", jobs);
}
