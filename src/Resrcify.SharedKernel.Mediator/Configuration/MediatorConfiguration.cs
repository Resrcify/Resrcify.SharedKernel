using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Abstractions.Modules;
using Resrcify.SharedKernel.Mediator.Behaviors;
using Resrcify.SharedKernel.Mediator.Modules;
using Resrcify.SharedKernel.Mediator.Publishing;

namespace Resrcify.SharedKernel.Mediator.Configuration;

public sealed class MediatorConfiguration
{
    private readonly List<Assembly> _assemblies = [];
    private readonly Dictionary<Assembly, List<Func<Type, bool>?>> _typeFilters = [];
    private readonly List<Type> _openBehaviorTypes = [];
    private readonly List<OpenBehaviorRegistration> _openBehaviorRegistrations = [];
    private readonly List<ServiceDescriptor> _processorRegistrations = [];

    /// <summary>The assemblies whose handlers are registered (behaviors and processors are registered explicitly).</summary>
    internal IReadOnlyCollection<Assembly> Assemblies => _assemblies;

    /// <summary>
    /// Whether the scan registers <paramref name="type"/> of one of <see cref="Assemblies"/>: one of its assembly's
    /// registrations has no filter, or a filter that accepts it.
    /// </summary>
    internal bool Includes(Type type)
        => _typeFilters.TryGetValue(type.Assembly, out var filters)
            && filters.Exists(filter => filter is null || filter(type));

    internal IReadOnlyCollection<Type> OpenBehaviorTypes => _openBehaviorTypes;

    /// <summary>The behaviors to register, in order: the first is the outermost.</summary>
    internal IReadOnlyCollection<OpenBehaviorRegistration> OpenBehaviorRegistrations => _openBehaviorRegistrations;

    internal NotificationPublishStrategy NotificationPublishStrategy { get; private set; } = NotificationPublishStrategy.Sequential;

    internal ServiceLifetime MediatorLifetime { get; private set; } = ServiceLifetime.Transient;

    /// <summary>Whether <see cref="ConfigureLogging"/> was called (its options then replace another call's defaults).</summary>
    internal bool LoggingConfigured { get; private set; }

    /// <summary>Whether <see cref="ConfigureUnitOfWork"/> was called.</summary>
    internal bool UnitOfWorkConfigured { get; private set; }

    /// <summary>Whether <see cref="ConfigureIdempotency"/> was called.</summary>
    internal bool IdempotencyConfigured { get; private set; }

    /// <summary>How <see cref="LoggingPipelineBehavior{TRequest, TResponse}"/> logs (see <see cref="ConfigureLogging"/>).</summary>
    internal LoggingPipelineOptions LoggingOptions { get; } = new();

    /// <summary>How <see cref="UnitOfWorkPipelineBehavior{TRequest, TResponse}"/> saves (see <see cref="ConfigureUnitOfWork"/>).</summary>
    internal UnitOfWorkPipelineOptions UnitOfWorkOptions { get; } = new();

    /// <summary>How <see cref="IdempotencyPipelineBehavior{TRequest, TResponse}"/> keeps results (see <see cref="ConfigureIdempotency"/>).</summary>
    internal IdempotencyPipelineOptions IdempotencyOptions { get; } = new();

    /// <summary>
    /// Whether <c>AddMediator</c> checks that every request asking for a behavior by its interface (an
    /// <see cref="ICachingQuery"/>, an <see cref="ITransactionalCommand"/>) has one registered (see
    /// <see cref="SkipBehaviorCheck"/>).
    /// </summary>
    internal bool ChecksBehaviors { get; private set; } = true;

    /// <summary>
    /// Whether <c>AddMediator</c> registers the FluentValidation validators of the scanned assemblies (see
    /// <see cref="SkipValidatorScan"/>).
    /// </summary>
    internal bool ScansValidators { get; private set; } = true;

    /// <summary>The pre- and post-processors to register, in order.</summary>
    internal IReadOnlyList<ServiceDescriptor> ProcessorRegistrations => _processorRegistrations;

    /// <summary>
    /// Registers the request handlers (<see cref="IRequestHandler{TRequest, TResponse}"/>,
    /// <see cref="IValueTaskRequestHandler{TRequest, TResponse}"/>, <see cref="IStreamRequestHandler{TRequest, TResponse}"/>),
    /// notification handlers (<see cref="INotificationHandler{TNotification}"/>), feature steps (every
    /// <see cref="IFeatureStep"/> as itself, scoped, internal ones included, unless registered already) and FluentValidation validators
    /// (every <c>IValidator&lt;T&gt;</c>, internal ones included, scoped, unless <see cref="SkipValidatorScan"/>) of
    /// <paramref name="assemblies"/>.
    /// Behaviors and processors in them are not registered: add them with <see cref="AddOpenBehavior(Type)"/>,
    /// <see cref="AddStandardBehaviors"/>, <see cref="AddRequestPreProcessor(Type)"/> and
    /// <see cref="AddRequestPostProcessor(Type)"/>, so they run only when asked for, in the order asked for.
    /// </summary>
    public MediatorConfiguration RegisterServicesFromAssemblies(params Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(assemblies);

        foreach (var assembly in assemblies)
            AddScan(assembly, filter: null);

        return this;
    }

    /// <summary>
    /// <see cref="RegisterServicesFromAssemblies(Assembly[])"/> for the types <paramref name="typeFilter"/> accepts only:
    /// their handlers, feature steps and validators are registered, the others' are not, and the behavior check looks at
    /// their requests only. An app hosting modules passes its scope's <c>Owns</c>
    /// (<c>cfg.RegisterServicesFromAssemblies(modules.Owns, assemblies)</c>), so its container holds its modules'
    /// handlers and no others. An assembly registered again without a filter is scanned whole.
    /// </summary>
    public MediatorConfiguration RegisterServicesFromAssemblies(
        Func<Type, bool> typeFilter,
        params Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(typeFilter);
        ArgumentNullException.ThrowIfNull(assemblies);

        foreach (var assembly in assemblies)
            AddScan(assembly, typeFilter);

        return this;
    }

    private void AddScan(
        Assembly assembly,
        Func<Type, bool>? filter)
    {
        _assemblies.Add(assembly);
        if (!_typeFilters.TryGetValue(assembly, out var filters))
        {
            filters = [];
            _typeFilters[assembly] = filters;
        }

        filters.Add(filter);
    }

    /// <summary>
    /// Adds an open generic behavior (<see cref="IPipelineBehavior{TRequest, TResponse}"/>,
    /// <see cref="IRequestPipelineBehavior{TRequest, TResponse}"/>, their ValueTask forms, or
    /// <see cref="IStreamPipelineBehavior{TRequest, TResponse}"/>) after those of its kind added before it: the first
    /// added is the outermost of its kind. The kinds don't interleave: every <see cref="IPipelineBehavior{TRequest, TResponse}"/>
    /// runs outside every <see cref="IRequestPipelineBehavior{TRequest, TResponse}"/> (likewise for the ValueTask
    /// forms), and a ValueTask behavior runs only for a ValueTask handler, a Task one only for a Task handler.
    /// </summary>
    public MediatorConfiguration AddOpenBehavior(Type behaviorType)
        => AddOpenBehavior(behaviorType, ServiceLifetime.Transient);

    /// <inheritdoc cref="AddOpenBehavior(Type)"/>
    public MediatorConfiguration AddOpenBehavior(Type behaviorType, ServiceLifetime lifetime)
    {
        MediatorConfigurationValidation.ValidateOpenBehaviorType(behaviorType);
        MediatorConfigurationValidation.ValidateLifetime(lifetime, nameof(lifetime));

        _openBehaviorTypes.Add(behaviorType);
        _openBehaviorRegistrations.Add(new OpenBehaviorRegistration(behaviorType, lifetime));

        return this;
    }

    /// <summary>
    /// Adds the standard behaviors, outermost first: Logging → Idempotency → Validation → NonConcurrent → Transaction →
    /// UnitOfWork → Caching (see <see cref="StandardBehavior"/>), after any behavior added before. <paramref name="configure"/> can leave one out
    /// or put the service's own behaviors between them.
    /// </summary>
    public MediatorConfiguration AddStandardBehaviors(Action<StandardBehaviorsOptions>? configure = null)
    {
        var options = new StandardBehaviorsOptions();
        configure?.Invoke(options);

        foreach (var behaviorType in options.BehaviorTypes())
            AddOpenBehavior(behaviorType);

        return this;
    }

    /// <summary>
    /// <see cref="AddStandardBehaviors"/> as the app's modules ask for it: Logging and Validation, the standard behaviors
    /// a module uses (the others left out), and each module's own behaviors placed among them, module by module in the
    /// app's order (each <see cref="IMediatorPipelineModule"/> of <paramref name="modules"/>,
    /// <see cref="IMediatorPipelineModule.ConfigurePipeline"/>). Modules without that hook add nothing.
    /// </summary>
    /// <remarks>
    /// As with <see cref="AddStandardBehaviors"/>, an app hosting modules (the scope registered before
    /// <c>AddMediator</c>) gets the module log scope outermost and the unit of work of the request's module, and each
    /// <see cref="IMediatorModule"/>'s behaviors after these. A composition without a scope builds a
    /// <see cref="ModulePipeline"/> itself and passes <c>pipeline.Apply</c> to <see cref="AddStandardBehaviors"/>.
    /// </remarks>
    public MediatorConfiguration AddModuleStandardBehaviors(ModuleScope modules)
    {
        ArgumentNullException.ThrowIfNull(modules);

        var pipeline = new ModulePipeline();
        foreach (var module in modules.Modules.OfType<IMediatorPipelineModule>())
            module.ConfigurePipeline(pipeline);

        return AddStandardBehaviors(pipeline.Apply);
    }

    /// <summary>Sets how <see cref="LoggingPipelineBehavior{TRequest, TResponse}"/> logs.</summary>
    public MediatorConfiguration ConfigureLogging(Action<LoggingPipelineOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(LoggingOptions);
        LoggingConfigured = true;
        return this;
    }

    /// <summary>
    /// Sets how <see cref="UnitOfWorkPipelineBehavior{TRequest, TResponse}"/> saves, e.g.
    /// <c>cfg.ConfigureUnitOfWork(uow =&gt; uow.ReturnPersistenceFailures = true)</c>.
    /// </summary>
    public MediatorConfiguration ConfigureUnitOfWork(Action<UnitOfWorkPipelineOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(UnitOfWorkOptions);
        UnitOfWorkConfigured = true;
        return this;
    }

    /// <summary>
    /// Sets how <see cref="IdempotencyPipelineBehavior{TRequest, TResponse}"/> keeps results, e.g.
    /// <c>cfg.ConfigureIdempotency(idempotency =&gt; idempotency.Expiration = TimeSpan.FromHours(1))</c>.
    /// </summary>
    public MediatorConfiguration ConfigureIdempotency(Action<IdempotencyPipelineOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(IdempotencyOptions);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(IdempotencyOptions.Expiration, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(IdempotencyOptions.InProgressTimeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(IdempotencyOptions.MaxKeyLength, 1);
        IdempotencyConfigured = true;
        return this;
    }

    /// <summary>
    /// Adds a pre-processor, run before the request's behaviors: an open generic type implementing
    /// <see cref="IRequestPreProcessor{TRequest}"/>, or a closed one (registered for each request it implements it for).
    /// </summary>
    public MediatorConfiguration AddRequestPreProcessor(Type processorType)
        => AddRequestPreProcessor(processorType, ServiceLifetime.Transient);

    /// <inheritdoc cref="AddRequestPreProcessor(Type)"/>
    public MediatorConfiguration AddRequestPreProcessor(Type processorType, ServiceLifetime lifetime)
        => AddProcessor(processorType, typeof(IRequestPreProcessor<>), lifetime);

    /// <summary>
    /// Adds a post-processor, run after the request's handler: an open generic type implementing
    /// <see cref="IRequestPostProcessor{TRequest, TResponse}"/>, or a closed one (registered for each request it
    /// implements it for).
    /// </summary>
    public MediatorConfiguration AddRequestPostProcessor(Type processorType)
        => AddRequestPostProcessor(processorType, ServiceLifetime.Transient);

    /// <inheritdoc cref="AddRequestPostProcessor(Type)"/>
    public MediatorConfiguration AddRequestPostProcessor(Type processorType, ServiceLifetime lifetime)
        => AddProcessor(processorType, typeof(IRequestPostProcessor<,>), lifetime);

    /// <summary>
    /// Turns off the check <c>AddMediator</c> makes: that every request implementing <see cref="ICachingQuery"/> or
    /// <see cref="ITransactionalCommand"/> has a behavior registered that handles it (one whose request type parameter
    /// is constrained to that interface, as <c>CachingPipelineBehavior</c> and <c>TransactionPipelineBehavior</c> are).
    /// Only for a service that registers that behavior after <c>AddMediator</c>, where the check can't see it.
    /// </summary>
    public MediatorConfiguration SkipBehaviorCheck()
    {
        ChecksBehaviors = false;
        return this;
    }

    /// <summary>
    /// Turns off the registration of the scanned assemblies' FluentValidation validators, for a service that registers
    /// them itself with another lifetime or a filter. A service calling <c>AddValidatorsFromAssembly</c> for the same
    /// assemblies doesn't need it: a validator is registered once, whichever comes first.
    /// </summary>
    public MediatorConfiguration SkipValidatorScan()
    {
        ScansValidators = false;
        return this;
    }

    public MediatorConfiguration UseNotificationPublishStrategy(
        NotificationPublishStrategy strategy)
    {
        NotificationPublishStrategy = strategy;
        return this;
    }

    public MediatorConfiguration UseMediatorLifetime(ServiceLifetime lifetime)
    {
        MediatorConfigurationValidation.ValidateMediatorLifetime(lifetime, nameof(lifetime));
        MediatorLifetime = lifetime;
        return this;
    }

    private MediatorConfiguration AddProcessor(
        Type processorType,
        Type openServiceType,
        ServiceLifetime lifetime)
    {
        MediatorConfigurationValidation.ValidateLifetime(lifetime, nameof(lifetime));
        foreach (var serviceType in MediatorConfigurationValidation.ProcessorServiceTypes(processorType, openServiceType))
            _processorRegistrations.Add(ServiceDescriptor.Describe(serviceType, processorType, lifetime));

        return this;
    }
}
