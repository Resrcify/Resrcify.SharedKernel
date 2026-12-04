using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Resrcify.SharedKernel.Abstractions.Modules;
using Resrcify.SharedKernel.Mediator.Behaviors;
using Resrcify.SharedKernel.Mediator.Configuration;

namespace Resrcify.SharedKernel.Mediator.Modules;

/// <summary>What <c>AddMediator</c> does differently in an app hosting modules.</summary>
internal static class ModuleMediatorRegistration
{
    // The standard behaviors that save, and their module-aware forms (the unit of work of the request's module).
    private static readonly Dictionary<Type, Type> ModuleAware = new()
    {
        [typeof(UnitOfWorkPipelineBehavior<,>)] = typeof(ModuleUnitOfWorkPipelineBehavior<,>),
        [typeof(TransactionPipelineBehavior<,>)] = typeof(ModuleTransactionPipelineBehavior<,>),
    };

    /// <summary>
    /// The behaviors to register: the module log scope first (the outermost, once: <paramref name="withLogScope"/> is
    /// false when an earlier <c>AddMediator</c> registered it), the app's own, the unit of work and transaction ones in
    /// their module-aware form, then each listed module's own behaviors (<see cref="IMediatorModule"/>), module by
    /// module in the app's order.
    /// </summary>
    public static List<OpenBehaviorRegistration> Behaviors(
        IReadOnlyCollection<OpenBehaviorRegistration> configured,
        ModuleScope modules,
        bool withLogScope)
    {
        ArgumentNullException.ThrowIfNull(configured);
        ArgumentNullException.ThrowIfNull(modules);

        List<OpenBehaviorRegistration> behaviors = withLogScope
            ? [new OpenBehaviorRegistration(typeof(ModuleLogScopePipelineBehavior<,>), ServiceLifetime.Transient)]
            : [];
        behaviors.AddRange(configured
            .Select(registration => ModuleAware.TryGetValue(registration.BehaviorType, out var moduleAware)
                ? registration with { BehaviorType = moduleAware }
                : registration));
        foreach (var module in modules.Modules.OfType<IMediatorModule>())
        {
            var own = new ModuleBehaviors();
            module.ConfigureMediator(own);
            behaviors.AddRange(own.Registrations);
        }

        return behaviors;
    }
}
