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
    public void Names_ShouldBeInTheOrderTheyWereAdded()
    {
        var jobs = new RunnableJobs()
            .Add<UpdateGuilds>("UpdateGuilds")
            .Add<PurgeLogs>("PurgeLogs");

        jobs.Names.ShouldBe(["UpdateGuilds", "PurgeLogs"]);
    }

    [Theory]
    [InlineData("UpdateGuilds")]
    [InlineData("updateGUILDS")]
    public void AName_ShouldBeAddedOnce_IgnoringCase(string again)
    {
        var jobs = new RunnableJobs().Add<UpdateGuilds>("UpdateGuilds");

        var thrown = Should.Throw<ArgumentException>(() => jobs.Add<PurgeLogs>(again));

        thrown.Message.ShouldContain("one name, one command");
        jobs.Names.Count.ShouldBe(1);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void ABlankName_ShouldBeRefused(string name)
        => Should.Throw<ArgumentException>(() => new RunnableJobs().Add<UpdateGuilds>(name));

    [Fact]
    public void AnUnknownName_ShouldRunNothing()
        => new RunnableJobs()
            .Add<UpdateGuilds>("UpdateGuilds")
            .Run("PurgeLogs", new EmptyServices(), default)
            .ShouldBeNull();

    internal sealed record UpdateGuilds : ICommand;

    internal sealed record PurgeLogs : ICommand;

    private sealed class EmptyServices : IServiceProvider
    {
        public object? GetService(Type serviceType)
            => null;
    }
}
