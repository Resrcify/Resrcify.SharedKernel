using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Resrcify.SharedKernel.Abstractions.Authorization;
using Resrcify.SharedKernel.Web.Authorization;

namespace Resrcify.SharedKernel.Web.Extensions;

/// <summary>
/// Reads who may call each of an app's endpoints, by the app's own mappings and policies: for the architecture test that
/// names every endpoint nobody said it about (ArchitectureTesting's <c>ConventionalEndpointAccessTests</c>).
/// </summary>
/// <example>
/// <code>
/// // In the app's architecture-test project:
/// protected override async Task&lt;IReadOnlyList&lt;EndpointAccess&gt;&gt; EndpointsAsync()
/// {
///     await using var app = ShopApp.Build([]);      // what the host's own Program builds, not started
///     return await app.GetEndpointAccessAsync();
/// }
/// </code>
/// </example>
public static class EndpointAccessExtensions
{
    /// <summary>
    /// Who may call each endpoint mapped on <paramref name="app"/>, which needn't be started: a <c>WebApplication</c>.
    /// </summary>
    /// <exception cref="InvalidOperationException">An endpoint names a policy the app doesn't have, or the app has no authorization.</exception>
    public static Task<IReadOnlyList<EndpointAccess>> GetEndpointAccessAsync(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return ReadAsync(app.DataSources.SelectMany(source => source.Endpoints), app.ServiceProvider);
    }

    /// <summary>
    /// Who may call each endpoint of a started app, by its container: for a test that has only that
    /// (<c>WebApplicationFactory.Services</c>). Before the start there is no endpoint in it.
    /// </summary>
    /// <exception cref="InvalidOperationException">An endpoint names a policy the app doesn't have, or the app has no authorization.</exception>
    public static Task<IReadOnlyList<EndpointAccess>> GetEndpointAccessAsync(this IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return ReadAsync(services.GetRequiredService<EndpointDataSource>().Endpoints, services);
    }

    private static async Task<IReadOnlyList<EndpointAccess>> ReadAsync(
        IEnumerable<Endpoint> endpoints,
        IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var policies = scope.ServiceProvider.GetRequiredService<IAuthorizationPolicyProvider>();
        var access = new List<EndpointAccess>();
        foreach (var endpoint in endpoints.Where(IsReachable))
            access.Add(await EndpointAccessReader.ReadAsync(endpoint, policies));
        return access;
    }

    // One kept only to make links to, which no request reaches.
    private static bool IsReachable(Endpoint endpoint)
        => endpoint.Metadata.GetMetadata<ISuppressMatchingMetadata>()?.SuppressMatching != true;
}
