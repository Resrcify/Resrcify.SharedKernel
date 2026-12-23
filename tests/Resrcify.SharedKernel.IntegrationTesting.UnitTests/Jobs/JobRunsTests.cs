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
public sealed class JobRunsTests
{
    private readonly CallCounter _ticks = new();

    [Fact]
    public async Task APausedJob_ShouldStillRun_WhenATestRunsIt()
    {
        using var host = await QuartzTestHost.StartAsync(_ticks, services => services.PauseCommandJob<QuartzTestHost.Tick>().PauseJob<QuartzTestHost.CountingJob>());
        var runs = await JobRuns.ListenToAsync(host.Services, TestContext.Current.CancellationToken);

        await runs.RunCommandJobAsync<QuartzTestHost.Tick>(TestContext.Current.CancellationToken);
        _ticks.Count.ShouldBe(1);
        await runs.RunJobAsync<QuartzTestHost.CountingJob>(TestContext.Current.CancellationToken);

        _ticks.Count.ShouldBe(2);
    }

    [Fact]
    public async Task AJob_ShouldStillRun_WhenATestRunsIt_InAHostThatPausedAllJobs()
    {
        using var host = await QuartzTestHost.StartAsync(_ticks, services => services.PauseAllJobs());
        var runs = await JobRuns.ListenToAsync(host.Services, TestContext.Current.CancellationToken);

        await runs.RunCommandJobAsync<QuartzTestHost.Tick>(TestContext.Current.CancellationToken);
        _ticks.Count.ShouldBe(1);
        await runs.RunJobAsync<QuartzTestHost.CountingJob>(TestContext.Current.CancellationToken);

        _ticks.Count.ShouldBe(2);
    }

    [Fact]
    public async Task AJobThatThrows_ShouldFailTheRun_WithItsReason()
    {
        using var host = await QuartzTestHost.StartAsync(_ticks, services => services.PauseJob<QuartzTestHost.ThrowingJob>());
        var runs = await JobRuns.ListenToAsync(host.Services, TestContext.Current.CancellationToken);

        var thrown = await Should.ThrowAsync<InvalidOperationException>(() => runs.RunJobAsync<QuartzTestHost.ThrowingJob>());

        thrown.Message.ShouldContain("ThrowingJob");
        thrown.Message.ShouldContain("The job broke.");
    }

    [Fact]
    public async Task RunAsync_ShouldRefuseAJobTheSchedulerDoesNotHave()
    {
        using var host = await QuartzTestHost.StartAsync(_ticks, _ => { });
        var runs = await JobRuns.ListenToAsync(host.Services, TestContext.Current.CancellationToken);

        var thrown = await Should.ThrowAsync<InvalidOperationException>(() => runs.RunAsync(new JobKey("Missing")));

        thrown.Message.ShouldContain("no job DEFAULT.Missing to run");
    }
}
