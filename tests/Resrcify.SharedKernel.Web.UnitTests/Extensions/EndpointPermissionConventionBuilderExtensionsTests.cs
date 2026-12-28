using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Resrcify.SharedKernel.Web.Authorization;
using Resrcify.SharedKernel.Web.Extensions;
using Resrcify.SharedKernel.Web.UnitTests.Hosting;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Web.UnitTests.Extensions;

/// <summary>What an endpoint that needs a permission answers, with a scheme that isn't JWT bearer.</summary>
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class EndpointPermissionConventionBuilderExtensionsTests
{
    [Theory]
    [InlineData("/orders", null, HttpStatusCode.Unauthorized)]
    [InlineData("/orders", "broken", HttpStatusCode.Unauthorized)]
    [InlineData("/orders", "scope=orders.write", HttpStatusCode.Forbidden)]
    [InlineData("/orders", "scope=orders.read", HttpStatusCode.OK)]
    [InlineData("/any-of-two", "scope=orders.write", HttpStatusCode.OK)]
    [InlineData("/any-of-two", "scope=stock.read", HttpStatusCode.Forbidden)]
    [InlineData("/both", "scope=orders.read", HttpStatusCode.Forbidden)]
    [InlineData("/both", "scope=orders.read orders.write", HttpStatusCode.OK)]
    [InlineData("/group/orders", "scope=orders.read", HttpStatusCode.Forbidden)]
    [InlineData("/group/orders", "scope=group.use orders.read", HttpStatusCode.OK)]
    [InlineData("/attribute", "scope=orders.write", HttpStatusCode.Forbidden)]
    [InlineData("/attribute", "scope=orders.read", HttpStatusCode.OK)]
    [InlineData("/open", null, HttpStatusCode.OK)]
    [InlineData("/open", "broken", HttpStatusCode.OK)]
    public async Task AnEndpoint_ShouldAnswerOnlyACallerWithItsPermission(
        string path,
        string? claims,
        HttpStatusCode expected)
    {
        await using var app = await StartAsync(services => services.AddEndpointPermissions());

        (await StatusAsync(app, path, claims)).ShouldBe(expected);
    }

    [Fact]
    public async Task AnEndpoint_ShouldNeverAnswerWithItsContent_WhenNothingChecksPermissions()
    {
        await using var app = await StartAsync(services => services.AddAuthorization());

        await Should.ThrowAsync<InvalidOperationException>(() => StatusAsync(app, "/orders", "scope=orders.read"));
    }

    [Fact]
    public async Task TheServicesDefaultPolicy_ShouldHoldForAPermissionToo()
    {
        await using var app = await StartAsync(services => services
            .AddEndpointPermissions()
            .SetDefaultPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().RequireClaim("active", "yes").Build()));

        (await StatusAsync(app, "/orders", "scope=orders.read")).ShouldBe(HttpStatusCode.Forbidden);
        (await StatusAsync(app, "/orders", "scope=orders.read; active=yes")).ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task AHandlerOfTheService_ShouldLetMoreCallersMeetAPermission()
    {
        await using var app = await StartAsync(services =>
        {
            services.AddEndpointPermissions();
            services.AddSingleton<IAuthorizationHandler, AdministratorsHandler>();
        });

        (await StatusAsync(app, "/orders", "role=administrator")).ShouldBe(HttpStatusCode.OK);
        (await StatusAsync(app, "/orders", "role=visitor")).ShouldBe(HttpStatusCode.Forbidden);
    }

    private static Task<WebApplication> StartAsync(Action<IServiceCollection> addAuthorization)
        => TestHosts.StartAsync(
            services =>
            {
                HeaderClaimsAuthentication.AddTo(services);
                addAuthorization(services);
            },
            app =>
            {
                app.MapGet("/orders", Answer).RequirePermission("orders.read");
                app.MapGet("/any-of-two", Answer).RequirePermission("orders.read", "orders.write");
                app.MapGet("/both", Answer).RequirePermission("orders.read").RequirePermission("orders.write");
                app.MapGroup("/group").RequirePermission("group.use").MapGet("/orders", Answer).RequirePermission("orders.read");
                app.MapGet("/attribute", [RequirePermission("orders.read")] () => Answer());
                app.MapGet("/open", Answer).AllowAnonymous();
            });

    private static IResult Answer()
        => Microsoft.AspNetCore.Http.Results.Ok();

    private static async Task<HttpStatusCode> StatusAsync(
        WebApplication app,
        string path,
        string? claims)
    {
        using var client = app.GetTestClient();
        using var request = HeaderClaimsAuthentication.Get(path, claims);
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        return response.StatusCode;
    }

    private sealed class AdministratorsHandler
        : AuthorizationHandler<PermissionRequirement>
    {
        protected override Task HandleRequirementAsync(
            AuthorizationHandlerContext context,
            PermissionRequirement requirement)
        {
            if (context.User.HasClaim("role", "administrator"))
                context.Succeed(requirement);
            return Task.CompletedTask;
        }
    }
}
