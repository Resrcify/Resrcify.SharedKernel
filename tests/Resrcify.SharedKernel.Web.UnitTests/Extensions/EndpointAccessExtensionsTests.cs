using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Resrcify.SharedKernel.Abstractions.Authorization;
using Resrcify.SharedKernel.Web.Authorization;
using Resrcify.SharedKernel.Web.Extensions;
using Resrcify.SharedKernel.Web.UnitTests.Hosting;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Web.UnitTests.Extensions;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class EndpointAccessExtensionsTests
{
    private static readonly string[] Expected =
    [
        "GET /both Permission books.read, books.write",
        "GET /forgotten Unstated ",
        "GET /me SignedIn ",
        "GET /open Open ",
        "GET /open-with-a-permission Open books.read",
        "GET /own-policy Permission books.audit",
        "GET /read Permission books.read",
        "GET /role Policy ",
        "GET /role-and-permission Permission books.read",
    ];

    [Fact]
    public async Task AnAppThatIsNotStarted_ShouldSayWhoMayCallEachEndpoint()
    {
        var builder = WebApplication.CreateBuilder();
        Register(builder.Services);
        await using var app = builder.Build();
        Map(app);

        Describe(await app.GetEndpointAccessAsync()).ShouldBe(Expected);
    }

    [Fact]
    public async Task AStartedApp_ShouldSayTheSame_ByItsContainer()
    {
        await using var app = await TestHosts.StartAsync(Register, Map);

        Describe(await app.Services.GetEndpointAccessAsync()).ShouldBe(Expected);
    }

    [Fact]
    public async Task APermissionNothingChecks_ShouldBeAnError_NotAProtectedEndpoint()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddAuthorization();
        await using var app = builder.Build();
        app.MapGet("/read", Answer).RequirePermission("books.read");

        await Should.ThrowAsync<InvalidOperationException>(() => app.GetEndpointAccessAsync());
    }

    private static void Register(IServiceCollection services)
    {
        HeaderClaimsAuthentication.AddTo(services);
        services
            .AddEndpointPermissions()
            .AddPolicy("auditors", policy => policy.AddRequirements(new PermissionRequirement("books.audit")));
    }

    private static void Map(WebApplication app)
    {
        app.MapGet("/read", Answer).RequirePermission("books.read");
        app.MapGet("/both", Answer).RequirePermission("books.read").RequirePermission("books.write");
        app.MapGet("/own-policy", Answer).RequireAuthorization("auditors");
        app.MapGet("/role", Answer).RequireAuthorization(new AuthorizeAttribute { Roles = "librarian" });
        app.MapGet("/role-and-permission", Answer)
            .RequirePermission("books.read")
            .RequireAuthorization(policy => policy.RequireRole("librarian"));
        app.MapGet("/me", Answer).RequireAuthorization();
        app.MapGet("/open", Answer).AllowAnonymous();
        app.MapGroup("/").AllowAnonymous().MapGet("/open-with-a-permission", Answer).RequirePermission("books.read");
        app.MapGet("/forgotten", Answer);
        app.MapGet("/only-a-link", Answer).WithMetadata(new SuppressMatchingMetadata());
    }

    private static IResult Answer()
        => Microsoft.AspNetCore.Http.Results.Ok();

    private static IEnumerable<string> Describe(IReadOnlyList<EndpointAccess> endpoints)
        => endpoints
            .Select(endpoint => $"{endpoint.Endpoint} {endpoint.Kind} {string.Join(", ", endpoint.Permissions)}")
            .Order(StringComparer.Ordinal);
}
