using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Web.Endpoints;
using Resrcify.SharedKernel.Web.Extensions;
using Resrcify.SharedKernel.Web.UnitTests.Hosting;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Web.UnitTests.Extensions;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class JobRunEndpointExtensionsTests
{
    private const string Route = "/api/Jobs/run";

    private readonly ISender _sender = Substitute.For<ISender>();

    [Fact]
    public async Task AJobThatSucceeds_ShouldAnswer204_AfterItsCommandWasSent()
    {
        _sender.Send(Arg.Any<IRequest<Result>>(), Arg.Any<CancellationToken>()).Returns(Result.Success());
        await using var app = await StartAsync(endpoints => endpoints.MapJobRuns(Route, jobs => jobs
            .Add<UpdateGuilds>("UpdateGuilds")
            .Add<PurgeLogs>("PurgeLogs")));

        using var response = await app.GetTestClient().PostAsJsonAsync(Route, new JobRunRequest("PurgeLogs"));

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await _sender.Received(1).Send(Arg.Any<PurgeLogs>(), Arg.Any<CancellationToken>());
        await _sender.DidNotReceive().Send(Arg.Any<UpdateGuilds>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TheName_ShouldBeMatchedIgnoringCase()
    {
        _sender.Send(Arg.Any<IRequest<Result>>(), Arg.Any<CancellationToken>()).Returns(Result.Success());
        await using var app = await StartAsync(endpoints => endpoints.MapJobRuns(Route, jobs => jobs.Add<UpdateGuilds>("UpdateGuilds")));

        using var response = await app.GetTestClient().PostAsJsonAsync(Route, new JobRunRequest("updateguilds"));

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task AJobThatFails_ShouldAnswerItsProblemDetails()
    {
        _sender.Send(Arg.Any<IRequest<Result>>(), Arg.Any<CancellationToken>())
            .Returns(Result.Failure(Error.NotFound("Guild.NotFound", "No guild.")));
        await using var app = await StartAsync(endpoints => endpoints.MapJobRuns(Route, jobs => jobs.Add<UpdateGuilds>("UpdateGuilds")));

        using var response = await app.GetTestClient().PostAsJsonAsync(Route, new JobRunRequest("UpdateGuilds"));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var answer = await response.ToResultAsync();
        answer.Errors.Single().Code.ShouldBe("Guild.NotFound");
    }

    [Fact]
    public async Task AnUnknownName_ShouldAnswer404_ListingTheJobs_WithoutEchoingTheName()
    {
        await using var app = await StartAsync(endpoints => endpoints.MapJobRuns(Route, jobs => jobs
            .Add<UpdateGuilds>("UpdateGuilds")
            .Add<PurgeLogs>("PurgeLogs")));

        using var response = await app.GetTestClient().PostAsJsonAsync(Route, new JobRunRequest("<script>"));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var body = await response.Content.ReadAsStringAsync();
        body.ShouldNotContain("script");
        var error = (await response.ToResultAsync()).Errors.Single();
        error.Code.ShouldBe(ErrorCodes.Jobs.UnknownJob);
        error.Message.ShouldContain("UpdateGuilds, PurgeLogs");
        await _sender.DidNotReceiveWithAnyArgs().Send(Arg.Any<IRequest<Result>>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task NoName_ShouldAnswer400(string? job)
    {
        await using var app = await StartAsync(endpoints => endpoints.MapJobRuns(Route, jobs => jobs.Add<UpdateGuilds>("UpdateGuilds")));

        using var response = await app.GetTestClient().PostAsJsonAsync(Route, new JobRunRequest(job));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.ToResultAsync()).Errors.Single().Code.ShouldBe(ErrorCodes.Jobs.MissingJob);
    }

    [Fact]
    public async Task ACommandMadeFromServices_AndOneWithAValue_ShouldBeSent()
    {
        _sender.Send(Arg.Any<IRequest<Result>>(), Arg.Any<CancellationToken>()).Returns(Result.Success());
        _sender.Send(Arg.Any<IRequest<Result<int>>>(), Arg.Any<CancellationToken>()).Returns(Result.Success(3));
        await using var app = await StartAsync(
            endpoints => endpoints.MapJobRuns(Route, jobs => jobs
                .Add("PurgeOld", services => new PurgeOlderThan(services.GetRequiredService<Retention>().Days))
                .Add<CountGuilds, Result<int>>("CountGuilds")),
            services => services.AddSingleton(new Retention(30)));
        var client = app.GetTestClient();

        using var purged = await client.PostAsJsonAsync(Route, new JobRunRequest("PurgeOld"));
        using var counted = await client.PostAsJsonAsync(Route, new JobRunRequest("CountGuilds"));

        purged.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        counted.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await _sender.Received(1).Send(Arg.Is<IRequest<Result>>(command => command.Equals(new PurgeOlderThan(30))), Arg.Any<CancellationToken>());
        await _sender.Received(1).Send(Arg.Any<CountGuilds>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TheEndpoint_ShouldDescribeItsJobsAndAnswers_ForOpenApi()
    {
        await using var app = await StartAsync(endpoints => endpoints.MapJobRuns(Route, jobs => jobs
            .Add<UpdateGuilds>("UpdateGuilds")
            .Add<PurgeLogs>("PurgeLogs")));

        var endpoint = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .Single(candidate => candidate.DisplayName!.Contains(Route, StringComparison.Ordinal));

        endpoint.Metadata.GetMetadata<IEndpointDescriptionMetadata>()!.Description.ShouldContain("UpdateGuilds, PurgeLogs");
        endpoint.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>()
            .Select(produces => produces.StatusCode)
            .ShouldContain(StatusCodes.Status204NoContent);
        endpoint.Metadata.GetMetadata<IAcceptsMetadata>()!.RequestType.ShouldBe(typeof(JobRunRequest));
    }

    [Fact]
    public async Task NoJob_ShouldBeRefused()
    {
        var thrown = await Should.ThrowAsync<ArgumentException>(
            () => StartAsync(endpoints => endpoints.MapJobRuns(Route, _ => { })));

        thrown.Message.ShouldContain("at least one job");
    }

    private async Task<WebApplication> StartAsync(
        Action<IEndpointRouteBuilder> map,
        Action<IServiceCollection>? services = null)
        => await TestHosts.StartAsync(
            collection =>
            {
                collection.AddSingleton(_sender);
                services?.Invoke(collection);
            },
            app => map(app));

    internal sealed record UpdateGuilds : ICommand;

    internal sealed record PurgeLogs : ICommand;

    internal sealed record PurgeOlderThan(int Days) : ICommand;

    internal sealed record CountGuilds : ICommand<int>;

    internal sealed record Retention(int Days);
}
