using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Web.Authorization;
using Resrcify.SharedKernel.Web.Extensions;
using Resrcify.SharedKernel.Web.UnitTests.Hosting;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Web.UnitTests.Authorization;

/// <summary>What a call is answered, refused by the mode Refuse and let through by the mode Count.</summary>
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class EndpointAuthorizationResultHandlerTests
{
    private const string Reader = "scope=shelf.read; client_id=reading-app";

    private const string Writer = "scope=shelf.write; client_id=writing-app";

    [Theory]
    [InlineData("/shelf/books", null, HttpStatusCode.Unauthorized, ErrorCodes.Authorization.NotSignedIn)]
    [InlineData("/shelf/books", "broken", HttpStatusCode.Unauthorized, ErrorCodes.Authorization.InvalidToken)]
    [InlineData("/shelf/books", Writer, HttpStatusCode.Forbidden, ErrorCodes.Authorization.PermissionMissing)]
    [InlineData("/shelf/forgotten", null, HttpStatusCode.Unauthorized, ErrorCodes.Authorization.NotSignedIn)]
    [InlineData("/shelf/forgotten", Reader, HttpStatusCode.Forbidden, ErrorCodes.Authorization.AccessNotStated)]
    [InlineData("/shelf/librarians", Reader, HttpStatusCode.Forbidden, ErrorCodes.Authorization.NotAllowed)]
    [InlineData("/shelf/librarians-books", Reader, HttpStatusCode.Forbidden, ErrorCodes.Authorization.NotAllowed)]
    public async Task ARefusal_ShouldSayWhy_InProblemDetailsACallerReadsBack(
        string path,
        string? claims,
        HttpStatusCode status,
        string code)
    {
        await using var app = await StartAsync(EndpointPermissionMode.Refuse);

        using var response = await SendAsync(app, path, claims);

        response.StatusCode.ShouldBe(status);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var result = await response.ToResultAsync(cancellationToken: TestContext.Current.CancellationToken);
        result.Errors.ShouldHaveSingleItem().Code.ShouldBe(code);
    }

    [Fact]
    public async Task ARefusal_ShouldNameThePermissionsThatWereMissing()
    {
        await using var app = await StartAsync(EndpointPermissionMode.Refuse);

        using var response = await SendAsync(app, "/shelf/either", "scope=other");

        var result = await response.ToResultAsync(cancellationToken: TestContext.Current.CancellationToken);
        result.Errors.ShouldHaveSingleItem().Message.ShouldBe("The request needs the permission shelf.read or shelf.write.");
    }

    [Theory]
    [InlineData("/shelf/books", null, "not_signed_in", "unknown")]
    [InlineData("/shelf/books", "broken", "invalid_token", "unknown")]
    [InlineData("/shelf/books", Writer, "permission_missing", "writing-app")]
    [InlineData("/shelf/forgotten", null, "access_not_stated", "unknown")]
    [InlineData("/shelf/forgotten", Reader, "access_not_stated", "reading-app")]
    public async Task Counting_ShouldLetTheCallThrough_AndCountIt(
        string path,
        string? claims,
        string reason,
        string client)
    {
        using var metric = Requests();
        await using var app = await StartAsync(EndpointPermissionMode.Count);

        using var response = await SendAsync(app, path, claims);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        TagsOf(metric).ShouldBe($"endpoint=GET {path}, outcome=counted, reason={reason}, client={client}");
    }

    [Theory]
    [InlineData("/shelf/librarians", null, HttpStatusCode.Unauthorized)]
    [InlineData("/shelf/librarians", Reader, HttpStatusCode.Forbidden)]
    [InlineData("/shelf/librarians-books", null, HttpStatusCode.Unauthorized)]
    [InlineData("/shelf/librarians-books", Reader, HttpStatusCode.Forbidden)]
    [InlineData("/shelf/signed-in-books", null, HttpStatusCode.Unauthorized)]
    public async Task Counting_ShouldStillRefuse_WhatTheServiceAsksForAnotherWay(
        string path,
        string? claims,
        HttpStatusCode expected)
    {
        using var metric = Requests();
        await using var app = await StartAsync(EndpointPermissionMode.Count);

        using var response = await SendAsync(app, path, claims);

        response.StatusCode.ShouldBe(expected);
        TagsOf(metric).ShouldContain("outcome=refused");
    }

    [Fact]
    public async Task Counting_ShouldLetASignedInCallerThrough_OnAnEndpointThatAlsoAsksForALogin()
    {
        await using var app = await StartAsync(EndpointPermissionMode.Count);

        using var response = await SendAsync(app, "/shelf/signed-in-books", Writer);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Counting_ShouldStillRefuse_WhatAHandlerOfTheServiceRefusesOutright()
    {
        await using var app = await StartAsync(
            EndpointPermissionMode.Count,
            services => services.AddSingleton<IAuthorizationHandler, NobodyHandler>());

        using var response = await SendAsync(app, "/shelf/books", Writer);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Counting_ShouldStillRefuse_WhatTheServicesOwnFallbackPolicyRefuses()
    {
        await using var app = await StartAsync(
            EndpointPermissionMode.Count,
            services => services.AddAuthorizationBuilder().SetFallbackPolicy(
                new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build()));

        using var nobody = await SendAsync(app, "/shelf/forgotten", null);
        using var reader = await SendAsync(app, "/shelf/forgotten", Reader);

        nobody.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        reader.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData(EndpointPermissionMode.Refuse)]
    [InlineData(EndpointPermissionMode.Count)]
    public async Task AnAllowedCall_ShouldBeCountedWithoutItsClient(EndpointPermissionMode mode)
    {
        using var metric = Requests();
        await using var app = await StartAsync(mode);

        using var response = await SendAsync(app, "/shelf/books", Reader);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        TagsOf(metric).ShouldBe("endpoint=GET /shelf/books, outcome=allowed, reason=none");
    }

    [Theory]
    [InlineData(EndpointPermissionMode.Refuse, null)]
    [InlineData(EndpointPermissionMode.Refuse, Reader)]
    [InlineData(EndpointPermissionMode.Count, null)]
    [InlineData(EndpointPermissionMode.Count, Reader)]
    public async Task RoutingsOwnAnswers_ShouldStayWhatTheyAre(
        EndpointPermissionMode mode,
        string? claims)
    {
        await using var app = await StartAsync(mode);

        using var unknownPath = await SendAsync(app, "/shelf/nowhere", claims);
        using var wrongMethod = await SendAsync(app, "/shelf/returns", claims);

        unknownPath.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        wrongMethod.StatusCode.ShouldBe(HttpStatusCode.MethodNotAllowed);
    }

    [Fact]
    public async Task AnAnswerWithoutAnEndpoint_ShouldNotBeGiven_UnlessOnlyCounting()
    {
        using var metric = Requests();
        await using var refusing = await StartAsync(EndpointPermissionMode.Refuse);
        await using var counting = await StartAsync(EndpointPermissionMode.Count);

        using var refused = await SendAsync(refusing, "/shelf/file", Reader);
        using var counted = await SendAsync(counting, "/shelf/file", Reader);

        refused.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBeEmpty();
        counted.StatusCode.ShouldBe(HttpStatusCode.OK);
        metric.GetMeasurementSnapshot()
            .Select(Describe)
            .ShouldContain("endpoint=(no endpoint), outcome=counted, reason=access_not_stated, client=reading-app");
    }

    [Fact]
    public async Task AnAnswerTheSchemeWrote_ShouldBeLeftAlone()
    {
        await using var app = await StartAsync(
            EndpointPermissionMode.Refuse,
            services => services.Configure<HeaderClaimsOptions>(
                HeaderClaimsAuthentication.SchemeName,
                options => options.ChallengeBody = "sign in at the desk"));

        using var response = await SendAsync(app, "/shelf/books", null);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe("sign in at the desk");
    }

    private static Task<WebApplication> StartAsync(
        EndpointPermissionMode mode,
        Action<IServiceCollection>? also = null)
        => TestHosts.StartAsync(
            services =>
            {
                HeaderClaimsAuthentication.AddTo(services);
                services.AddEndpointPermissions(options => options.Mode = mode);
                also?.Invoke(services);
            },
            app =>
            {
                app.UseRouting();
                app.UseAuthentication();
                app.UseAuthorization();
                app.Use((context, next) => context.Request.Path == "/shelf/file"
                    ? context.Response.WriteAsync("a file", context.RequestAborted)
                    : next(context));

                app.MapGet("/shelf/books", Answer).RequirePermission("shelf.read");
                app.MapGet("/shelf/either", Answer).RequirePermission("shelf.read", "shelf.write");
                app.MapGet("/shelf/forgotten", Answer);
                app.MapGet("/shelf/librarians", Answer).RequireAuthorization(policy => policy.RequireRole("librarian"));
                app.MapGet("/shelf/librarians-books", Answer)
                    .RequirePermission("shelf.read")
                    .RequireAuthorization(policy => policy.RequireRole("librarian"));
                app.MapGet("/shelf/signed-in-books", Answer).RequirePermission("shelf.read").RequireAuthorization();
                app.MapPost("/shelf/returns", Answer).AllowAnonymous();
            });

    private static IResult Answer()
        => Microsoft.AspNetCore.Http.Results.Ok();

    private static async Task<HttpResponseMessage> SendAsync(
        WebApplication app,
        string path,
        string? claims)
    {
        using var client = app.GetTestClient();
        using var request = HeaderClaimsAuthentication.Get(path, claims);
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    // Everything the process counts meanwhile; this class' endpoints are its own.
    private static MetricCollector<long> Requests()
        => new(null, EndpointAuthorizationDiagnostics.MeterName, EndpointAuthorizationDiagnostics.RequestsName);

    private static string TagsOf(MetricCollector<long> metric)
        => metric.GetMeasurementSnapshot()
            .Select(Describe)
            .Where(tags => tags.Contains("/shelf/", StringComparison.Ordinal))
            .ShouldHaveSingleItem();

    private static string Describe(CollectedMeasurement<long> measurement)
        => string.Join(
            ", ",
            new List<string> { "endpoint", "outcome", "reason", "client" }
                .Where(measurement.Tags.ContainsKey)
                .Select(tag => $"{tag}={measurement.Tags[tag]}"));

    private sealed class NobodyHandler
        : IAuthorizationHandler
    {
        public Task HandleAsync(AuthorizationHandlerContext context)
        {
            context.Fail(new AuthorizationFailureReason(this, "closed for stocktaking"));
            return Task.CompletedTask;
        }
    }
}
