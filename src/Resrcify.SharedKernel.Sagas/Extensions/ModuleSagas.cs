using System;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Resrcify.SharedKernel.Abstractions.Modules;
using Resrcify.SharedKernel.Abstractions.UnitOfWork;

namespace Resrcify.SharedKernel.Sagas.Extensions;

/// <summary>Where a saga runs and is stored in an app hosting modules.</summary>
internal static class ModuleSagas
{
    /// <summary>
    /// Whether <typeparamref name="TSaga"/> is the app's: always without modules; with them, when a listed module owns
    /// it. A saga whose module has its own database must be stored in it.
    /// </summary>
    /// <exception cref="InvalidOperationException">The saga's module has its own database, and it isn't <typeparamref name="TDbContext"/>.</exception>
    public static bool IsHosted<TSaga, TDbContext>(IServiceCollection services)
        where TDbContext : DbContext
    {
        var modules = services.FindModuleScope();
        if (modules is null)
            return true;

        var module = modules.ModuleOf(typeof(TSaga));
        if (module is null)
            return false;

        var hasDatabase = services.Any(descriptor => descriptor.ServiceType == typeof(IUnitOfWork)
            && descriptor.IsKeyedService
            && Equals(descriptor.ServiceKey, module.Name));
        if (hasDatabase && !ReferenceEquals(modules.ModuleOf(typeof(TDbContext)), module))
            throw new InvalidOperationException(
                $"{typeof(TSaga).Name} belongs to module '{module.Name}', which has its own database: its sagas are stored "
                + $"there, not in {typeof(TDbContext).Name}. Register them with AddSagas<{module.Name}'s DbContext>.");

        return true;
    }
}
