using System;
using Microsoft.Extensions.DependencyInjection;
using Resrcify.SharedKernel.Abstractions.Modules;
using Resrcify.SharedKernel.Abstractions.UnitOfWork;

namespace Resrcify.SharedKernel.Mediator.Modules;

/// <summary>
/// The unit of work a request saves through in an app hosting modules: its module's own (the <see cref="IUnitOfWork"/>
/// keyed by the module's name, which a module's database registers) when it has one, else the app's single one.
/// </summary>
internal static class ModuleUnitOfWork
{
    public static IUnitOfWork For<TRequest>(
        IServiceProvider services,
        ModuleScope modules)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(modules);

        var module = modules.ModuleOf(typeof(TRequest));
        if (module is not null && services.GetKeyedService<IUnitOfWork>(module.Name) is { } own)
            return own;

        return services.GetService<IUnitOfWork>()
            ?? throw new InvalidOperationException(
                $"{typeof(TRequest).Name} saves through a unit of work, and there is none: "
                + (module is null
                    ? "no listed module owns it and the app has no database of its own."
                    : $"its module '{module.Name}' has no database (AddModuleDatabase) and the app has none of its own."));
    }
}
