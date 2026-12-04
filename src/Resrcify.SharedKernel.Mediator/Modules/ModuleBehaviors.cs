using System;
using System.Collections.Generic;
using Microsoft.Extensions.DependencyInjection;
using Resrcify.SharedKernel.Mediator.Configuration;

namespace Resrcify.SharedKernel.Mediator.Modules;

/// <summary>The pipeline behaviors one module adds (<see cref="IMediatorModule.ConfigureMediator"/>), in order.</summary>
public sealed class ModuleBehaviors
{
    private readonly List<OpenBehaviorRegistration> _registrations = [];

    /// <summary>The behaviors added, outermost first.</summary>
    internal IReadOnlyList<OpenBehaviorRegistration> Registrations => _registrations;

    /// <summary>
    /// Adds an open generic behavior (transient), after the ones the module added before it; the kinds don't interleave,
    /// as with <see cref="MediatorConfiguration.AddOpenBehavior(Type)"/>.
    /// </summary>
    public ModuleBehaviors AddOpenBehavior(Type behaviorType)
        => AddOpenBehavior(behaviorType, ServiceLifetime.Transient);

    /// <inheritdoc cref="AddOpenBehavior(Type)"/>
    public ModuleBehaviors AddOpenBehavior(
        Type behaviorType,
        ServiceLifetime lifetime)
    {
        MediatorConfigurationValidation.ValidateOpenBehaviorType(behaviorType);
        MediatorConfigurationValidation.ValidateLifetime(lifetime, nameof(lifetime));

        _registrations.Add(new OpenBehaviorRegistration(behaviorType, lifetime));
        return this;
    }
}
