using System;
using System.Diagnostics.CodeAnalysis;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Web.Endpoints;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Web.UnitTests.Endpoints;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class RunnableJobsTests
{
    [Fact]
    public void Jobs_ShouldBeInTheOrderTheyWereAdded()
    {
        var jobs = new RunnableJobs<RunJobRequest, JobType>()
            .Add<PurgeLogs>(JobType.PurgeLogs)
            .Add<UpdateGuilds>(JobType.UpdateGuilds);

        jobs.Jobs.ShouldBe([JobType.PurgeLogs, JobType.UpdateGuilds]);
    }

    [Fact]
    public void AJob_ShouldBeAddedOnce()
    {
        var jobs = new RunnableJobs<RunJobRequest, JobType>().Add<UpdateGuilds>(JobType.UpdateGuilds);

        var thrown = Should.Throw<ArgumentException>(() => jobs.Add(JobType.UpdateGuilds, _ => new PurgeLogs()));

        thrown.Message.ShouldContain("one job, one command");
        jobs.Jobs.Count.ShouldBe(1);
    }

    [Fact]
    public void AJobNotAdded_ShouldRunNothing()
        => new RunnableJobs<RunJobRequest, JobType>()
            .Add<UpdateGuilds>(JobType.UpdateGuilds)
            .Run(
                JobType.PurgeLogs,
                new RunJobRequest(JobType.PurgeLogs),
                new EmptyServices(),
                TestContext.Current.CancellationToken).ShouldBeNull();

    internal enum JobType
    {
        UpdateGuilds,
        PurgeLogs,
    }

    internal sealed record RunJobRequest(JobType Job);

    internal sealed record UpdateGuilds : ICommand;

    internal sealed record PurgeLogs : ICommand;

    private sealed class EmptyServices : IServiceProvider
    {
        public object? GetService(Type serviceType)
            => null;
    }
}
