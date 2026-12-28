using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Resrcify.SharedKernel.Web.ComponentTests.SignIn;
using Resrcify.SharedKernel.Web.Extensions;
using Xunit;

namespace Resrcify.SharedKernel.Web.ComponentTests.Library;

/// <summary>
/// A library's service: it checks the access tokens of <see cref="SignInService"/> and says per endpoint which
/// permission it needs. Written as any app would, against the packages' public surface.
/// </summary>
internal static class LibraryApp
{
    public static WebApplication Build(
        SignInService signIn,
        Dictionary<string, string?>? settings = null,
        Action<IServiceCollection>? also = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:Authority"] = SignInService.Issuer,
            ["Jwt:Issuer"] = SignInService.Issuer,
            ["Jwt:Audience"] = AccessToken.Audience,
            ["EndpointPermissions:ClaimTypes:0"] = SignInService.PermissionClaim,
        });
        builder.Configuration.AddInMemoryCollection(settings);

        builder.Services.AddJwtBearerAuthentication(
            builder.Configuration,
            bearer => bearer.BackchannelHttpHandler = signIn);
        builder.Services.AddEndpointPermissions(builder.Configuration);
        builder.Services.AddHealthChecks();
        builder.Services.AddOpenApi();
        builder.Services
            .AddControllers()
            .AddApplicationPart(typeof(LibraryApp).Assembly)
            .EnableInternalControllers(typeof(MembersController));
        also?.Invoke(builder.Services);

        var app = builder.Build();
        app.MapGet("/books/{id:int}", (int id) => $"book {id}").RequirePermission("books.read");
        app.MapPost("/loans", () => TypedResults.Ok("lent")).RequirePermission("loans.write", "library.manage");
        app.MapGet("/opening-hours", () => "9 to 5").AllowAnonymous();
        app.MapGet("/stocktaking", () => "1,204 books").RequireAuthorization(policy => policy.RequireRole("librarian"));
        app.MapControllers();
        app.MapHealthEndpoints();
        app.MapOpenApi().AllowAnonymous();
        return app;
    }

    public static async Task<WebApplication> StartAsync(
        SignInService signIn,
        Dictionary<string, string?>? settings = null,
        Action<IServiceCollection>? also = null,
        Action<WebApplication>? map = null)
    {
        var app = Build(signIn, settings, also);
        map?.Invoke(app);
        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }

    /// <summary>Settings that only count the calls that would be refused.</summary>
    public static Dictionary<string, string?> OnlyCounting()
        => new() { ["EndpointPermissions:Mode"] = "Count" };

    /// <summary>The answer to a call with <paramref name="token"/>, or without a login.</summary>
    public static async Task<HttpResponseMessage> CallAsync(
        this WebApplication app,
        string path,
        string? token = null,
        HttpMethod? method = null)
    {
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(method ?? HttpMethod.Get, new Uri(path, UriKind.Relative));
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }
}
