using System;
using System.Linq;
using System.Reflection;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Resrcify.SharedKernel.Abstractions.Modules;
using Resrcify.SharedKernel.Web.Abstractions;

namespace Resrcify.SharedKernel.Web.Modules;

/// <summary>
/// One module's <see cref="IEndpoint"/>s, registered and mapped by the module itself (its
/// <see cref="IWebAppModule.Register"/> and <see cref="IWebAppModule.Map"/>), so its routes can be mapped into a builder
/// of its own: a route group with a prefix, or one requiring an authorization policy for all of them.
/// </summary>
/// <remarks>
/// <c>AddEndpoints</c> / <c>MapEndpoints</c> (Web.Extensions) take every endpoint the app's modules own at once; these take
/// one module's. A module's endpoints are those it owns: in an app hosting modules, the ones whose owner in its
/// <see cref="ModuleScope"/> is the module (<see cref="ModuleScope.ModuleOf"/>: with nested prefixes, the longest wins);
/// without a scope, the ones within the module's namespaces (<see cref="ModuleScope.IsWithin"/>).
/// </remarks>
/// <example>
/// <code>
/// public void Register(IHostApplicationBuilder builder)
///     =&gt; builder.Services.AddModuleEndpoints(this, typeof(OrdersEndpoint).Assembly);
///
/// public void Map(IEndpointRouteBuilder endpoints)
/// {
///     var admins = endpoints.MapGroup(string.Empty);
///     admins.RequireAuthorization(policy =&gt; policy.RequireRole("Admin"));
///     admins.MapModuleEndpoints(this);
/// }
/// </code>
/// </example>
public static class ModuleEndpointExtensions
{
    /// <summary>
    /// Registers the <see cref="IEndpoint"/>s of <paramref name="assemblies"/> that <paramref name="module"/> owns
    /// (transient, once each, in the assemblies' type order).
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The app hosts modules and <paramref name="module"/> isn't one of them.
    /// </exception>
    public static IServiceCollection AddModuleEndpoints(
        this IServiceCollection services,
        IAppModule module,
        params Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(assemblies);

        var scope = services.FindModuleScope();
        EnsureListed(scope, module);

        var descriptors = assemblies
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsAbstract: false, IsInterface: false }
                && type.IsAssignableTo(typeof(IEndpoint))
                && IsOwnedBy(scope, module, type))
            .Select(type => ServiceDescriptor.Transient(typeof(IEndpoint), type));
        services.TryAddEnumerable(descriptors);

        return services;
    }

    /// <summary>
    /// Maps the registered <see cref="IEndpoint"/>s <paramref name="module"/> owns into <paramref name="endpoints"/>, in
    /// the order they were registered: the app itself, or a group (e.g. one requiring a policy of every route mapped into
    /// it). Another module's endpoints are left alone.
    /// </summary>
    /// <returns><paramref name="endpoints"/>.</returns>
    /// <exception cref="InvalidOperationException">
    /// The app hosts modules and <paramref name="module"/> isn't one of them.
    /// </exception>
    public static IEndpointRouteBuilder MapModuleEndpoints(
        this IEndpointRouteBuilder endpoints,
        IAppModule module)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(module);

        var scope = endpoints.ServiceProvider.GetService<ModuleScope>();
        EnsureListed(scope, module);

        var owned = endpoints.ServiceProvider
            .GetServices<IEndpoint>()
            .Where(endpoint => IsOwnedBy(scope, module, endpoint.GetType()));
        foreach (var endpoint in owned)
            endpoint.MapEndpoint(endpoints);

        return endpoints;
    }

    private static bool IsOwnedBy(
        ModuleScope? scope,
        IAppModule module,
        Type type)
        => scope is null
            ? ModuleScope.IsWithin(type, module.Namespaces ?? [])
            : string.Equals(scope.ModuleOf(type)?.Name, module.Name, StringComparison.Ordinal);

    private static void EnsureListed(
        ModuleScope? scope,
        IAppModule module)
    {
        if (scope is not null && scope.Find(module.Name) is null)
            throw new InvalidOperationException(
                $"Module '{module.Name}' isn't one of the app's modules: a module that isn't listed has no endpoints " +
                "(list it in AddModules).");
    }
}
