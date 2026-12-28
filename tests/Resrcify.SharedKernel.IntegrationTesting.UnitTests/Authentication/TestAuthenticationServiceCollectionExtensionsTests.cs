using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Resrcify.SharedKernel.IntegrationTesting.Authentication;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.IntegrationTesting.UnitTests.Authentication;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class TestAuthenticationServiceCollectionExtensionsTests
{
    private static readonly Uri MePath = new("/me", UriKind.Relative);
    private static readonly Uri Admin = new("/admin", UriKind.Relative);
    private static readonly Uri Orders = new("/orders", UriKind.Relative);

    [Fact]
    public async Task ARequestWithoutAUser_ShouldBeAnonymous_AndGet401()
    {
        await using var app = await StartAsync();

        using var response = await app.GetTestClient().GetAsync(MePath, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task AUser_ShouldBeSignedIn_AsTheIdTheHeaderNames()
    {
        await using var app = await StartAsync();
        var client = app.GetTestClient().SignedInAs(new TestUser("user-1"));

        var me = await client.GetFromJsonAsync<Me>(MePath, cancellationToken: TestContext.Current.CancellationToken);

        me!.NameIdentifier.ShouldBe("user-1");
        me.Subject.ShouldBe("user-1");
        me.Name.ShouldBe("user-1");
    }

    [Fact]
    public async Task ARole_ShouldBeWhatARolePolicyReads()
    {
        await using var app = await StartAsync();

        using var user = await app.GetTestClient().SignedInAs(new TestUser("user-1")).GetAsync(
            Admin,
            TestContext.Current.CancellationToken);
        using var admin = await app.GetTestClient().SignedInAs(new TestUser("admin-1") { Roles = ["Reader", "Admin"] }).GetAsync(
            Admin,
            TestContext.Current.CancellationToken);

        user.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        admin.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task APermission_ShouldBeAClaimOfTheConfiguredType()
    {
        await using var app = await StartAsync(options => options.PermissionClaimType = "permission");
        using var request = new HttpRequestMessage(HttpMethod.Get, Orders);
        request.SignedInAs(new TestUser("user-1") { Permissions = ["orders.read"] });

        using var allowed = await app.GetTestClient().SendAsync(request, TestContext.Current.CancellationToken);
        using var refused = await app.GetTestClient().SignedInAs(new TestUser("user-2") { Permissions = ["other"] }).GetAsync(
            Orders,
            TestContext.Current.CancellationToken);

        allowed.StatusCode.ShouldBe(HttpStatusCode.OK);
        refused.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task APermission_ShouldBeInTheStandardsClaim_UnlessConfigured()
    {
        await using var app = await StartAsync();

        using var response = await app.GetTestClient().SignedInAs(new TestUser("user-1") { Permissions = ["orders.read"] }).GetAsync(
            Orders,
            TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task OtherClaims_ShouldBeAddedAsTypeAndValue()
    {
        await using var app = await StartAsync();
        var client = app.GetTestClient().SignedInAs(new TestUser("user-1")
        {
            Claims = [new("department", "sales"), new("tenant", "a=b")],
        });

        var me = await client.GetFromJsonAsync<Me>(MePath, cancellationToken: TestContext.Current.CancellationToken);

        me!.Claims.ShouldContain("department=sales");
        me.Claims.ShouldContain("tenant=a=b");
    }

    [Fact]
    public async Task AClaimWithoutAType_ShouldFailTheSignIn()
    {
        await using var app = await StartAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, MePath);
        request.Headers.Add(TestAuthentication.UserHeader, "user-1");
        request.Headers.Add(TestAuthentication.ClaimHeader, "no-separator");

        using var response = await app.GetTestClient().SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public void SigningInAgain_ShouldReplaceTheUserBefore()
    {
        using var client = new HttpClient();

        client
            .SignedInAs(new TestUser("admin-1") { Roles = ["Admin"] })
            .SignedInAs(new TestUser("user-1"));

        client.DefaultRequestHeaders.GetValues(TestAuthentication.UserHeader).ShouldBe(["user-1"]);
        client.DefaultRequestHeaders.Contains(TestAuthentication.RoleHeader).ShouldBeFalse();
    }

    [Fact]
    public void AUserWithoutAnId_ShouldBeRefused()
        => Should.Throw<ArgumentException>(() => new TestUser(" "));

    // A service with a default scheme of its own (a cookie's challenge would redirect): the test scheme takes over from it.
    private static async Task<WebApplication> StartAsync(Action<TestAuthenticationOptions>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.WebHost.UseTestServer();
        builder.Services
            .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie();
        builder.Services.AddAuthorizationBuilder()
            .AddPolicy("ReadOrders", policy => policy.RequireClaim(configure is null ? "scope" : "permission", "orders.read"));
        builder.Services.AddTestAuthentication(configure);

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/me", (ClaimsPrincipal user) => new Me(
                user.FindFirstValue(ClaimTypes.NameIdentifier),
                user.FindFirstValue(TestAuthentication.SubjectClaim),
                user.Identity?.Name,
                [.. user.Claims.Select(claim => $"{claim.Type}={claim.Value}")]))
            .RequireAuthorization();
        app.MapGet("/admin", () => TypedResults.Ok()).RequireAuthorization(policy => policy.RequireRole("Admin"));
        app.MapGet("/orders", () => TypedResults.Ok()).RequireAuthorization("ReadOrders");
        await app.StartAsync();
        return app;
    }

    internal sealed record Me(
        string? NameIdentifier,
        string? Subject,
        string? Name,
        string[] Claims);
}
