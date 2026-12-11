using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Asp.Versioning;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Web.Extensions;
using Resrcify.SharedKernel.Web.UnitTests.Hosting;
using Resrcify.SharedKernel.Web.Versioning;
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

    private static readonly DateTime PayoutTime = new(2026, 12, 9, 18, 0, 0, DateTimeKind.Utc);

    private readonly ISender _sender = Substitute.For<ISender>();

    [Fact]
    public async Task AJobThatSucceeds_ShouldAnswer204_AfterItsCommandWasSent()
    {
        _sender.Send(Arg.Any<IRequest<Result>>(), Arg.Any<CancellationToken>()).Returns(Result.Success());
        await using var app = await StartAsync(endpoints => MapAllJobs(endpoints));

        using var response = await app.GetTestClient().PostAsJsonAsync(
            Route,
            new RunJobRequest(JobType.PurgeLogs),
            cancellationToken: TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await _sender.Received(1).Send(Arg.Any<PurgeLogs>(), Arg.Any<CancellationToken>());
        await _sender.DidNotReceive().Send(Arg.Any<UpdateGuilds>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AJobThatFails_ShouldAnswerItsProblemDetails()
    {
        _sender.Send(Arg.Any<IRequest<Result>>(), Arg.Any<CancellationToken>())
            .Returns(Result.Failure(Error.NotFound("Guild.NotFound", "No guild.")));
        await using var app = await StartAsync(endpoints => MapAllJobs(endpoints));

        using var response = await app.GetTestClient().PostAsJsonAsync(
            Route,
            new RunJobRequest(JobType.UpdateGuilds),
            cancellationToken: TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var answer = await response.ToResultAsync(cancellationToken: TestContext.Current.CancellationToken);
        answer.Errors.Single().Code.ShouldBe("Guild.NotFound");
    }

    [Theory]
    [InlineData("""{ "job": "Nope" }""")]
    [InlineData("""{ "job": "<script>" }""")]
    [InlineData("""{ "job": null }""")]
    public async Task ANameTheEnumDoesNotHave_ShouldFailTheBinding_With400(string body)
    {
        await using var app = await StartAsync(endpoints => MapAllJobs(endpoints));

        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await app.GetTestClient().PostAsync(
            new Uri(Route, UriKind.Relative),
            content,
            TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        await _sender.DidNotReceiveWithAnyArgs().Send(Arg.Any<IRequest<Result>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ANumberTheEnumDoesNotDefine_ShouldAnswer404UnknownJob()
    {
        await using var app = await StartAsync(endpoints => MapAllJobs(endpoints));

        using var content = new StringContent("""{ "job": 42 }""", Encoding.UTF8, "application/json");
        using var response = await app.GetTestClient().PostAsync(
            new Uri(Route, UriKind.Relative),
            content,
            TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var error = (await response.ToResultAsync(cancellationToken: TestContext.Current.CancellationToken)).Errors.Single();
        error.Code.ShouldBe(ErrorCodes.Jobs.UnknownJob);
        error.Message.ShouldBe("The requested job is not recognized.");
        await _sender.DidNotReceiveWithAnyArgs().Send(Arg.Any<IRequest<Result>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ACommandMadeFromTheBody_TheServices_OrReturningAValue_ShouldBeSent()
    {
        _sender.Send(Arg.Any<IRequest<Result>>(), Arg.Any<CancellationToken>()).Returns(Result.Success());
        _sender.Send(Arg.Any<IRequest<Result<int>>>(), Arg.Any<CancellationToken>()).Returns(Result.Success(3));
        await using var app = await StartAsync(
            endpoints => MapAllJobs(endpoints),
            services => services.AddSingleton(new Retention(30)));
        var client = app.GetTestClient();

        using var paid = await client.PostAsJsonAsync(
            Route,
            new RunJobRequest(JobType.Payouts, PayoutTime),
            cancellationToken: TestContext.Current.CancellationToken);
        using var purged = await client.PostAsJsonAsync(
            Route,
            new RunJobRequest(JobType.PurgeOld),
            cancellationToken: TestContext.Current.CancellationToken);
        using var counted = await client.PostAsJsonAsync(
            Route,
            new RunJobRequest(JobType.CountGuilds),
            cancellationToken: TestContext.Current.CancellationToken);

        paid.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        purged.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        counted.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await _sender.Received(1).Send(Arg.Is<IRequest<Result>>(command => command.Equals(new Payouts(PayoutTime))), Arg.Any<CancellationToken>());
        await _sender.Received(1).Send(Arg.Is<IRequest<Result>>(command => command.Equals(new PurgeOlderThan(30))), Arg.Any<CancellationToken>());
        await _sender.Received(1).Send(Arg.Any<CountGuilds>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TheEndpoint_ShouldDeclareNoDescriptionAndNoAnswerOfItsOwn()
    {
        await using var app = await StartAsync(endpoints => MapAllJobs(endpoints));

        var endpoint = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .Single(candidate => candidate.DisplayName!.Contains(Route, StringComparison.Ordinal));

        endpoint.Metadata.GetMetadata<IEndpointDescriptionMetadata>().ShouldBeNull();
        endpoint.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>().ShouldBeEmpty();
        endpoint.Metadata.GetMetadata<IAcceptsMetadata>()!.RequestType.ShouldBe(typeof(RunJobRequest));
    }

    [Fact]
    public async Task TheOpenApiDocument_ShouldBeTheOneOfAHandWrittenEndpoint_WithTheSameBody()
    {
        var handWritten = await OpenApiDocumentAsync(endpoints => endpoints
            .MapPost(
                Route,
                async Task<IResult> (
                    [FromBody] RunJobRequest request,
                    [FromServices] ISender sender,
                    CancellationToken cancellationToken) =>
                {
                    await sender.Send(new UpdateGuilds(), cancellationToken);
                    return Microsoft.AspNetCore.Http.Results.NoContent();
                })
            .WithName("Jobs.RunJob")
            .Accepts<RunJobRequest>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest));
        var plainHandWritten = await OpenApiDocumentAsync(endpoints => endpoints
            .MapPost(
                Route,
                async Task<IResult> (
                    [FromBody] RunJobRequest request,
                    [FromServices] ISender sender,
                    CancellationToken cancellationToken) =>
                {
                    await sender.Send(new UpdateGuilds(), cancellationToken);
                    return Microsoft.AspNetCore.Http.Results.NoContent();
                })
            .WithName("Jobs.RunJob"));
        var mapped = await OpenApiDocumentAsync(endpoints => MapAllJobs(endpoints)
            .WithName("Jobs.RunJob")
            .Accepts<RunJobRequest>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest));
        var plainMapped = await OpenApiDocumentAsync(endpoints => MapAllJobs(endpoints).WithName("Jobs.RunJob"));

        mapped.ShouldBe(handWritten);
        plainMapped.ShouldBe(plainHandWritten);
        mapped.ShouldContain("\"RunJobRequest\"");
        mapped.ShouldContain("\"JobType\"");
    }

    [Fact]
    public async Task AJobWithoutACommand_ShouldBeRefused()
    {
        var thrown = await Should.ThrowAsync<ArgumentException>(
            () => StartAsync(endpoints => endpoints.MapJobRuns<RunJobRequest, JobType>(
                Route,
                request => request.Job,
                jobs => jobs.Add<UpdateGuilds>(JobType.UpdateGuilds))));

        thrown.Message.ShouldContain("none for PurgeLogs, Payouts, PurgeOld, CountGuilds");
    }

    private static RouteHandlerBuilder MapAllJobs(IEndpointRouteBuilder endpoints)
        => endpoints.MapJobRuns<RunJobRequest, JobType>(Route, request => request.Job, jobs => jobs
            .Add<UpdateGuilds>(JobType.UpdateGuilds)
            .Add<PurgeLogs>(JobType.PurgeLogs)
            .Add(JobType.Payouts, request => new Payouts(request.At))
            .Add(JobType.PurgeOld, (_, services) => new PurgeOlderThan(services.GetRequiredService<Retention>().Days))
            .Add<CountGuilds, Result<int>>(JobType.CountGuilds));

    // The documents as a service serves them: SharedKernel's versioning and OpenAPI, the endpoint in the version set.
    private static async Task<string> OpenApiDocumentAsync(Func<IEndpointRouteBuilder, RouteHandlerBuilder> map)
    {
        await using var app = await TestHosts.StartAsync(
            services => services.AddServiceApiVersioning(),
            app =>
            {
                app.CreateApiVersionSet();
                map(app)
                    .WithApiVersionSet(ApiVersioning.VersionSet)
                    .HasApiVersion(new ApiVersion(1, 0));
                app.MapOpenApi();
            });
        return await app.GetTestClient().GetStringAsync(new Uri("/openapi/v1.json", UriKind.Relative));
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

    [JsonConverter(typeof(JsonStringEnumConverter<JobType>))]
    internal enum JobType
    {
        UpdateGuilds,
        PurgeLogs,
        Payouts,
        PurgeOld,
        CountGuilds,
    }

    internal sealed record RunJobRequest(
        JobType Job,
        DateTime? At = null);

    internal sealed record UpdateGuilds : ICommand;

    internal sealed record PurgeLogs : ICommand;

    internal sealed record Payouts(DateTime? At) : ICommand;

    internal sealed record PurgeOlderThan(int Days) : ICommand;

    internal sealed record CountGuilds : ICommand<int>;

    internal sealed record Retention(int Days);
}
