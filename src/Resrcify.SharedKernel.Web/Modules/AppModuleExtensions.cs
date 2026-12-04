using System;
using System.Linq;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Resrcify.SharedKernel.Abstractions.Modules;

namespace Resrcify.SharedKernel.Web.Modules;

/// <summary>The host's module loop: register each module in order, keep the list, map each in the same order.</summary>
public static class AppModuleExtensions
{
    /// <summary>
    /// Registers the app's modules: first their <see cref="ModuleScope"/> (so every package registered from here on, the
    /// modules' own registrations included, sees which modules the app hosts), then each module's
    /// <see cref="IWebAppModule.Register"/>, in the order given. Call it once.
    /// </summary>
    /// <returns>The scope, for the host's own wiring (e.g. the mediator's scan filter, <see cref="ModuleScope.Owns"/>).</returns>
    /// <exception cref="InvalidOperationException">The app's modules are registered already.</exception>
    public static ModuleScope AddModules(
        this IHostApplicationBuilder builder,
        params IWebAppModule[] modules)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(modules);

        var scope = new ModuleScope(modules);
        builder.Services.AddModuleScope(scope);
        foreach (var module in modules)
            module.Register(builder);

        return scope;
    }

    /// <summary>Maps each module's endpoints (<see cref="IWebAppModule.Map"/>), in the order they were added.</summary>
    /// <exception cref="InvalidOperationException">No modules were added (<see cref="AddModules"/>).</exception>
    public static IEndpointRouteBuilder MapModules(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var scope = endpoints.ServiceProvider.GetService<ModuleScope>()
            ?? throw new InvalidOperationException(
                "MapModules maps the modules AddModules added, and there are none: call builder.AddModules(...) first.");
        foreach (var module in scope.Modules.OfType<IWebAppModule>())
            module.Map(endpoints);

        return endpoints;
    }
}
