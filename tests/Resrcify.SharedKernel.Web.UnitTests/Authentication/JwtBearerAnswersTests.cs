using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Time.Testing;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Web.Authorization;
using Resrcify.SharedKernel.Web.Extensions;
using Resrcify.SharedKernel.Web.UnitTests.Hosting;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Web.UnitTests.Authentication;

/// <summary>What the JWT bearer scheme answers when it can't check a token, and beside its own 401 and 403.</summary>
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class JwtBearerAnswersTests
    : IDisposable
{
    private readonly ScriptedDiscovery _discovery = new();

    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);

    [Fact]
    public async Task ACallWithAToken_ShouldBeAskedToTryAgain_WhileTheKeysWereNeverFetched()
    {
        _discovery.IsDown = true;
        await using var app = await StartAsync();

        using var response = await GetAsync(app, "/keys/orders", _discovery.Token("orders.read"));

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        response.Headers.RetryAfter.ShouldNotBeNull().Delta.ShouldBe(TimeSpan.FromSeconds(5));
        response.Headers.WwwAuthenticate.ShouldBeEmpty();
        var error = (await response.ToResultAsync(cancellationToken: TestContext.Current.CancellationToken)).Errors.ShouldHaveSingleItem();
        error.Code.ShouldBe(ErrorCodes.Authorization.KeysUnavailable);
        error.IsTransient().ShouldBeTrue();
    }

    [Fact]
    public async Task ACallWithAToken_ShouldBeAnswered_OnceTheKeysCanBeFetched()
    {
        _discovery.IsDown = true;
        await using var app = await StartAsync();
        var token = _discovery.Token("orders.read");
        using var before = await GetAsync(app, "/keys/orders", token);

        _discovery.IsDown = false;
        _time.Advance(TimeSpan.FromSeconds(5));
        using var after = await GetAsync(app, "/keys/orders", token);

        before.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        after.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ACallWithoutAToken_ShouldBeA401_AndAskForNoKeys()
    {
        _discovery.IsDown = true;
        await using var app = await StartAsync();

        using var response = await GetAsync(app, "/keys/orders", token: null);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.ToString().ShouldBe("Bearer");
        _discovery.Fetches.ShouldBe(0);
    }

    [Fact]
    public async Task AnOpenEndpoint_ShouldAnswer_WhileTheKeysWereNeverFetched()
    {
        _discovery.IsDown = true;
        await using var app = await StartAsync();

        using var response = await GetAsync(app, "/keys/opening-hours", _discovery.Token("orders.read"));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Counting_ShouldLetTheCallThrough_WhileTheKeysWereNeverFetched_AndCountIt()
    {
        using var metric = new MetricCollector<long>(
            null,
            EndpointAuthorizationDiagnostics.MeterName,
            EndpointAuthorizationDiagnostics.RequestsName);
        _discovery.IsDown = true;
        await using var app = await StartAsync(mode: EndpointPermissionMode.Count);

        using var response = await GetAsync(app, "/keys/orders", _discovery.Token("orders.read"));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var tags = metric.GetMeasurementSnapshot()
            .Select(measurement => measurement.Tags)
            .Where(tags => Equals(tags["endpoint"], "GET /keys/orders"))
            .ShouldHaveSingleItem();
        tags["outcome"].ShouldBe("counted");
        tags["reason"].ShouldBe("keys_unavailable");
    }

    [Fact]
    public async Task Counting_ShouldStillAskTheCallerToTryAgain_WhereTheServiceAsksForALoginAnotherWay()
    {
        _discovery.IsDown = true;
        await using var app = await StartAsync(mode: EndpointPermissionMode.Count);

        using var response = await GetAsync(app, "/keys/signed-in", _discovery.Token("orders.read"));

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        response.Headers.RetryAfter.ShouldNotBeNull();
    }

    [Theory]
    [InlineData("Bearer", "Bearer error=\"insufficient_scope\"")]
    [InlineData("Bearer realm=\"orders\"", "Bearer realm=\"orders\", error=\"insufficient_scope\"")]
    public async Task ACallWithoutThePermission_ShouldSayInsufficientScope(
        string challenge,
        string expected)
    {
        await using var app = await StartAsync(bearer => bearer.Challenge = challenge);

        using var response = await GetAsync(app, "/keys/orders", _discovery.Token("orders.write"));

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        response.Headers.WwwAuthenticate.ToString().ShouldBe(expected);
    }

    [Fact]
    public async Task TheServicesOwnEvents_ShouldRunAsEver()
    {
        var events = new OwnEvents();
        await using var app = await StartAsync(bearer => bearer.Events = events);

        using var allowed = await GetAsync(app, $"/keys/orders?token={_discovery.Token("orders.read")}", token: null);
        using var forbidden = await GetAsync(app, "/keys/orders", _discovery.Token("orders.write"));
        using var refused = await GetAsync(app, "/keys/orders", "no.valid.token");

        allowed.StatusCode.ShouldBe(HttpStatusCode.OK);
        forbidden.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        refused.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        events.Seen.ShouldBe(["validated", "validated", "forbidden", "failed", "challenge"]);
    }

    public void Dispose()
        => _discovery.Dispose();

    private Task<WebApplication> StartAsync(
        Action<JwtBearerOptions>? configure = null,
        EndpointPermissionMode mode = EndpointPermissionMode.Refuse)
        => TestHosts.StartAsync(
            services =>
            {
                services.AddSingleton<TimeProvider>(_time);
                services.AddJwtBearerAuthentication(
                    Configuration(),
                    bearer =>
                    {
                        bearer.ConfigurationManager = _discovery;
                        configure?.Invoke(bearer);
                    });
                services.AddEndpointPermissions(options => options.Mode = mode);
            },
            app =>
            {
                app.MapGet("/keys/orders", Answer).RequirePermission("orders.read");
                app.MapGet("/keys/signed-in", Answer).RequirePermission("orders.read").RequireAuthorization();
                app.MapGet("/keys/opening-hours", Answer).AllowAnonymous();
            });

    private static IResult Answer()
        => Microsoft.AspNetCore.Http.Results.Ok();

    private static IConfiguration Configuration()
        => new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Authority"] = ScriptedDiscovery.Issuer,
                ["Jwt:Issuer"] = ScriptedDiscovery.Issuer,
                ["Jwt:Audience"] = ScriptedDiscovery.Audience,
            })
            .Build();

    private static async Task<HttpResponseMessage> GetAsync(
        WebApplication app,
        string path,
        string? token)
    {
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    // As a service writes them: a class of its own, taking the token from somewhere else.
    private sealed class OwnEvents
        : JwtBearerEvents
    {
        public List<string> Seen { get; } = [];

        public override Task MessageReceived(MessageReceivedContext context)
        {
            context.Token = context.Request.Query["token"];
            return Task.CompletedTask;
        }

        public override Task TokenValidated(TokenValidatedContext context)
            => See("validated");

        public override Task AuthenticationFailed(AuthenticationFailedContext context)
            => See("failed");

        public override Task Challenge(JwtBearerChallengeContext context)
            => See("challenge");

        public override Task Forbidden(ForbiddenContext context)
            => See("forbidden");

        private Task See(string what)
        {
            Seen.Add(what);
            return Task.CompletedTask;
        }
    }
}
