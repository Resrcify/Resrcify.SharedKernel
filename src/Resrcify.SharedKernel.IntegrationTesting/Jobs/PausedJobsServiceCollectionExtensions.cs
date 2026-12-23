using System;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Quartz;
using Resrcify.SharedKernel.UnitOfWork.BackgroundJobs;

namespace Resrcify.SharedKernel.IntegrationTesting.Jobs;

/// <summary>
/// Keeps a test host's scheduled jobs from firing on their own schedule: each job named, or every job, is paused before
/// the host's scheduler starts, so a run that spans a job's time never has it fire inside the host. Its trigger stays;
/// the test runs the job itself when it wants a run (<see cref="JobRuns"/>, a job-run endpoint).
/// </summary>
/// <remarks>
/// Call it from the fixture's <c>ConfigureTestServices</c>, after the service's own registrations. The host fails to start
/// when the scheduler has started already (a job could have fired: Quartz's <c>AwaitApplicationStarted</c> was turned
/// off) or has no such job (scheduled under another key, or not at all), instead of leaving the job running silently.
/// </remarks>
/// <example>
/// <code>
/// protected override void ConfigureTestServices(IServiceCollection services)
///     =&gt; services
///         .PauseCommandJob&lt;UpdatePricesCommand&gt;()
///         .PauseJob&lt;ProcessOutboxMessagesJob&lt;OrdersDbContext&gt;&gt;();
/// </code>
/// </example>
public static class PausedJobsServiceCollectionExtensions
{
    /// <summary>
    /// Pauses the command job sending <typeparamref name="TCommand"/> (a <c>Result</c>), whichever overload of
    /// <c>AddIntervalCommandJob</c> / <c>AddCronCommandJob</c> scheduled it.
    /// </summary>
    public static IServiceCollection PauseCommandJob<TCommand>(this IServiceCollection services)
        => services.PauseJob(IntervalJobSetup.CommandJobKeyFor<TCommand>());

    /// <summary>Pauses the command job sending <typeparamref name="TCommand"/> returning <typeparamref name="TResponse"/>.</summary>
    public static IServiceCollection PauseCommandJob<TCommand, TResponse>(this IServiceCollection services)
        => services.PauseJob(IntervalJobSetup.CommandJobKeyFor<TCommand, TResponse>());

    /// <summary>Pauses the job <typeparamref name="TJob"/>, under the key <c>AddIntervalJob</c> gives it.</summary>
    public static IServiceCollection PauseJob<TJob>(this IServiceCollection services)
        where TJob : IJob
        => services.PauseJob(IntervalJobSetup.JobKeyFor<TJob>());

    /// <summary>Pauses the job scheduled under <paramref name="job"/>.</summary>
    public static IServiceCollection PauseJob(
        this IServiceCollection services,
        JobKey job)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(job);
        services.Configure<PausedJobsOptions>(paused => paused.Jobs.Add(job));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, PausedJobs>());
        return services;
    }

    /// <summary>
    /// Pauses every job of the host before its scheduler starts, and holds every trigger added after: a one-off run the
    /// service asks for itself (an outbox wake-up's <c>TriggerJob</c>) is stored paused and never fires. A run the test
    /// asks for through <see cref="JobRuns"/> still runs.
    /// </summary>
    /// <remarks>
    /// Quartz's <c>PauseAll</c> after the host started paused the triggers only after the scheduler could have fired
    /// them, and only in the trigger groups that had a trigger then; this pauses before the start, the default trigger
    /// group and every job group included.
    /// </remarks>
    public static IServiceCollection PauseAllJobs(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.Configure<PausedJobsOptions>(paused => paused.AllJobs = true);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, PausedJobs>());
        return services;
    }
}
