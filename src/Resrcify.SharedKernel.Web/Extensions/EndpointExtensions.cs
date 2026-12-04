using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Resrcify.SharedKernel.Abstractions.Modules;
using Resrcify.SharedKernel.Web.Abstractions;

namespace Resrcify.SharedKernel.Web.Extensions;

public static class EndpointExtensions
{
    /// <summary>
    /// Registers every <see cref="IEndpoint"/> of <paramref name="assemblies"/> (transient). In an app hosting modules
    /// (<see cref="ModuleScope"/>), only those its modules own: a module that isn't listed has no endpoints.
    /// </summary>
    public static IServiceCollection AddEndpoints(
        this IServiceCollection services,
        params Assembly[] assemblies)
    {
        var modules = services.FindModuleScope();
        ServiceDescriptor[] serviceDescriptors = assemblies
            .SelectMany(a => a.GetTypes())
            .Where(type => type is { IsAbstract: false, IsInterface: false } &&
                           type.IsAssignableTo(typeof(IEndpoint)))
            .Where(type => modules is null || modules.Owns(type))
            .Select(type => ServiceDescriptor.Transient(typeof(IEndpoint), type))
            .ToArray();

        services.TryAddEnumerable(serviceDescriptors);

        return services;
    }

    /// <summary>
    /// Maps every registered <see cref="IEndpoint"/>. In an app hosting modules (<see cref="ModuleScope"/>), only those
    /// its modules own, also when <see cref="AddEndpoints"/> ran before the modules were added.
    /// </summary>
    public static IApplicationBuilder MapEndpoints(
        this WebApplication app,
        RouteGroupBuilder? routeGroupBuilder = null)
    {
        IEnumerable<IEndpoint> endpoints = app.Services.GetRequiredService<IEnumerable<IEndpoint>>();
        var modules = app.Services.GetService<ModuleScope>();

        IEndpointRouteBuilder builder = routeGroupBuilder is null
            ? app
            : routeGroupBuilder;

        foreach (IEndpoint endpoint in endpoints.Where(endpoint => modules is null || modules.Owns(endpoint.GetType())))
            endpoint.MapEndpoint(builder);

        return app;
    }
}
