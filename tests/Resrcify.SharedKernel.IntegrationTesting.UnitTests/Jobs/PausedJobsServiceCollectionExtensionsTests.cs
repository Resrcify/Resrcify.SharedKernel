using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Quartz;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.IntegrationTesting.Jobs;
using Resrcify.SharedKernel.IntegrationTesting.UnitTests.Hosts;
using Resrcify.SharedKernel.IntegrationTesting.Waiting;
using Resrcify.SharedKernel.Mediator.Extensions;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.UnitOfWork.BackgroundJobs;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.IntegrationTesting.UnitTests.Jobs;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class PausedJobsServiceCollectionExtensionsTests
{
    private readonly CallCounter _ticks = new();

    [Fact]
    public async Task PauseCommandJob_ShouldPauseTheJobsTrigger_BeforeTheSchedulerStarts()
    {
        using var host = await QuartzTestHost.StartAsync(_ticks, services => services
            .PauseCommandJob<QuartzTestHost.Tick>()
            .PauseJob<QuartzTestHost.CountingJob>());
        var scheduler = await host.Services.GetRequiredService<ISchedulerFactory>().GetScheduler(TestContext.Current.CancellationToken);

        (await TriggerStateOf(scheduler, IntervalJobSetup.CommandJobKeyFor<QuartzTestHost.Tick>())).ShouldBe(TriggerState.Paused);
        (await TriggerStateOf(scheduler, IntervalJobSetup.JobKeyFor<QuartzTestHost.CountingJob>())).ShouldBe(TriggerState.Paused);
        _ticks.Count.ShouldBe(0);
    }

    [Fact]
    public async Task PauseJob_ShouldFailTheStart_ForAJobTheSchedulerDoesNotHave()
    {
        var thrown = await Should.ThrowAsync<InvalidOperationException>(
            () => QuartzTestHost.StartAsync(_ticks, services => services.PauseJob(new JobKey("Renamed"))));

        thrown.Message.ShouldContain("no job DEFAULT.Renamed to pause");
    }

    [Fact]
    public async Task PauseJob_ShouldFailTheStart_WhenTheSchedulerStartedFirst()
    {
        var thrown = await Should.ThrowAsync<InvalidOperationException>(
            () => QuartzTestHost.StartAsync(
                _ticks,
                services => services.PauseJob<QuartzTestHost.CountingJob>(),
                awaitApplicationStarted: false));

        thrown.Message.ShouldContain("could have fired already");
    }

    [Fact]
    public async Task PauseAllJobs_ShouldPauseEveryJobsTrigger_BeforeTheSchedulerStarts()
    {
        using var host = await QuartzTestHost.StartAsync(_ticks, services => services.PauseAllJobs());
        var scheduler = await host.Services.GetRequiredService<ISchedulerFactory>().GetScheduler(TestContext.Current.CancellationToken);

        (await TriggerStateOf(scheduler, IntervalJobSetup.CommandJobKeyFor<QuartzTestHost.Tick>())).ShouldBe(TriggerState.Paused);
        (await TriggerStateOf(scheduler, IntervalJobSetup.JobKeyFor<QuartzTestHost.CountingJob>())).ShouldBe(TriggerState.Paused);
        (await TriggerStateOf(scheduler, IntervalJobSetup.JobKeyFor<QuartzTestHost.ThrowingJob>())).ShouldBe(TriggerState.Paused);
        _ticks.Count.ShouldBe(0);
    }

    [Fact]
    public async Task PauseAllJobs_ShouldHoldTheTriggersAddedAfterTheStart()
    {
        using var host = await QuartzTestHost.StartAsync(_ticks, services => services.PauseAllJobs());
        var scheduler = await host.Services.GetRequiredService<ISchedulerFactory>().GetScheduler(TestContext.Current.CancellationToken);
        var counting = IntervalJobSetup.JobKeyFor<QuartzTestHost.CountingJob>();

        await scheduler.TriggerJob(counting, cancellationToken: TestContext.Current.CancellationToken);
        await scheduler.ScheduleJob(TriggerBuilder.Create()
            .WithIdentity("Later", "AGroupNoTriggerHadBefore")
            .ForJob(IntervalJobSetup.CommandJobKeyFor<QuartzTestHost.Tick>())
            .StartNow()
            .Build(), cancellationToken: TestContext.Current.CancellationToken);

        var countingTriggers = await scheduler.GetTriggersOfJob(counting, cancellationToken: TestContext.Current.CancellationToken);
        countingTriggers.Count.ShouldBe(2);
        foreach (var trigger in countingTriggers)
            (await scheduler.GetTriggerState(trigger.Key, TestContext.Current.CancellationToken)).ShouldBe(TriggerState.Paused);
        (await scheduler.GetTriggerState(
            new TriggerKey("Later", "AGroupNoTriggerHadBefore"),
            TestContext.Current.CancellationToken)).ShouldBe(TriggerState.Paused);
        _ticks.Count.ShouldBe(0);
    }

    [Fact]
    public async Task PauseAllJobs_ShouldFailTheStart_WhenTheSchedulerStartedFirst()
    {
        var thrown = await Should.ThrowAsync<InvalidOperationException>(
            () => QuartzTestHost.StartAsync(
                _ticks,
                services => services.PauseAllJobs(),
                awaitApplicationStarted: false));

        thrown.Message.ShouldContain("before all jobs could be paused");
    }

    private static async Task<TriggerState> TriggerStateOf(
        IScheduler scheduler,
        JobKey job)
    {
        var triggers = await scheduler.GetTriggersOfJob(job);
        return await scheduler.GetTriggerState(triggers[0].Key);
    }
}
