using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Quartz;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Abstractions.Modules;
using Resrcify.SharedKernel.UnitOfWork.BackgroundJobs;
using Resrcify.SharedKernel.UnitOfWork.UnitTests.Modules.Reports;
using Resrcify.SharedKernel.UnitOfWork.UnitTests.Models;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.UnitOfWork.UnitTests.BackgroundJobs;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class ModuleJobsTests
{
    [Fact]
    public async Task IntervalAndCronJobs_AreScheduled_WhenAListedModuleOwnsThem()
    {
        await using var provider = Build(withModules: true, quartz => quartz
            .AddIntervalJob<ReportJob>(TimeSpan.FromMinutes(5))
            .AddCronJob<NightlyReportJob>("0 0 3 * * ?")
            .AddIntervalCommandJob<SendReportCommand>(TimeSpan.FromMinutes(5)));

        var scheduler = await provider.GetRequiredService<ISchedulerFactory>().GetScheduler(TestContext.Current.CancellationToken);

        (await scheduler.GetJobDetail(IntervalJobSetup.JobKeyFor<ReportJob>(), TestContext.Current.CancellationToken)).ShouldNotBeNull();
        (await scheduler.GetJobDetail(
            IntervalJobSetup.JobKeyFor<NightlyReportJob>(),
            TestContext.Current.CancellationToken)).ShouldNotBeNull();
        (await scheduler.GetJobDetail(
            IntervalJobSetup.JobKeyFor<SendCommandJob<SendReportCommand>>(),
            TestContext.Current.CancellationToken)).ShouldNotBeNull();
    }

    [Fact]
    public async Task IntervalAndCronJobs_AreNotScheduled_WhenNoListedModuleOwnsThem()
    {
        await using var provider = Build(withModules: true, quartz => quartz
            .AddIntervalJob<NoopJob>(TimeSpan.FromMinutes(5))
            .AddCronJob<NoopJob>("0 0 3 * * ?")
            .AddIntervalCommandJob<UnlistedCommand>(TimeSpan.FromMinutes(5))
            .AddCronCommandJob<UnlistedCommand>("0 0 3 * * ?"));

        var scheduler = await provider.GetRequiredService<ISchedulerFactory>().GetScheduler(TestContext.Current.CancellationToken);

        (await scheduler.GetJobDetail(IntervalJobSetup.JobKeyFor<NoopJob>(), TestContext.Current.CancellationToken)).ShouldBeNull();
        (await scheduler.GetJobDetail(
            IntervalJobSetup.JobKeyFor<SendCommandJob<UnlistedCommand>>(),
            TestContext.Current.CancellationToken)).ShouldBeNull();
    }

    [Fact]
    public async Task Jobs_AreScheduled_WithoutModules()
    {
        await using var provider = Build(withModules: false, quartz => quartz
            .AddIntervalJob<NoopJob>(TimeSpan.FromMinutes(5))
            .AddIntervalCommandJob<UnlistedCommand>(TimeSpan.FromMinutes(5)));

        var scheduler = await provider.GetRequiredService<ISchedulerFactory>().GetScheduler(TestContext.Current.CancellationToken);

        (await scheduler.GetJobDetail(IntervalJobSetup.JobKeyFor<NoopJob>(), TestContext.Current.CancellationToken)).ShouldNotBeNull();
        (await scheduler.GetJobDetail(
            IntervalJobSetup.JobKeyFor<SendCommandJob<UnlistedCommand>>(),
            TestContext.Current.CancellationToken)).ShouldNotBeNull();
    }

    private static ServiceProvider Build(
        bool withModules,
        Action<IQuartzBuilder> configure)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(new FakeTimeProvider(new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero)));
        if (withModules)
            services.AddModuleScope(new ModuleScope([new ReportsModule()]));
        services.AddQuartz(configure);
        return services.BuildServiceProvider();
    }

    private sealed class ReportsModule
        : IAppModule
    {
        public string Name => "Reports";

        public IReadOnlyList<string> Namespaces { get; } = [typeof(ReportJob).Namespace!];
    }

    private sealed class UnlistedCommand
        : ICommand;
}
