using System;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;

namespace Resrcify.SharedKernel.Abstractions.Modules;

/// <summary>Keeps the app's <see cref="ModuleScope"/> in its service collection, where every package finds it.</summary>
public static class ModuleScopeServiceCollectionExtensions
{
    /// <summary>
    /// Registers <paramref name="scope"/> (a singleton): the packages registered after it read it while registering
    /// (the mediator's behaviors, a module's database), and the others at run time. The Web package's <c>AddModules</c>
    /// calls it before any module registers its services.
    /// </summary>
    /// <exception cref="InvalidOperationException">A scope is registered already: an app has one list of modules.</exception>
    public static IServiceCollection AddModuleScope(
        this IServiceCollection services,
        ModuleScope scope)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(scope);

        if (services.FindModuleScope() is not null)
            throw new InvalidOperationException(
                "The app's modules are registered already: an app has one list of modules (call AddModules once).");

        services.AddSingleton(scope);
        return services;
    }

    /// <summary>
    /// The app's <see cref="ModuleScope"/>, read from the registrations so far; <see langword="null"/> when the app
    /// hosts no modules (or registers them later). At run time, resolve <see cref="ModuleScope"/> from the container.
    /// </summary>
    public static ModuleScope? FindModuleScope(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services
            .Where(descriptor => descriptor.ServiceType == typeof(ModuleScope) && !descriptor.IsKeyedService)
            .Select(descriptor => descriptor.ImplementationInstance)
            .OfType<ModuleScope>()
            .LastOrDefault();
    }
}
