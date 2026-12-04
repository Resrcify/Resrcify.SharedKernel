using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using NetArchTest.Rules;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Abstractions.MessageBus;
using Resrcify.SharedKernel.Abstractions.Modules;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.ArchitectureTesting.Tests;

/// <summary>
/// The boundaries of an app's modules (<see cref="ModuleScope"/>), checked on the assemblies their types are in:
/// <list type="bullet">
///   <item>a module reaches another only through its public surface: the types in one of the other module's
///   <see cref="PublicSurface"/> namespaces (<c>&lt;module namespace&gt;.Contracts</c> by default: its integration
///   events, its requests for others), never its features, entities or infrastructure
///   (<see cref="Modules_Should_ReachAnotherModuleOnlyThroughItsPublicSurface"/>);</item>
///   <item>a module never references another module's DbContext, not even one in its public surface
///   (<see cref="Modules_Should_NotReferenceAnotherModulesDbContext"/>): its data is its own, and cross-module work goes
///   through integration events (the outbox) or the other module's contract, never a shared transaction;</item>
///   <item>the app's container holds only its modules' handlers and consumers
///   (<see cref="AppContainer_Should_HoldOnlyItsModulesHandlersAndConsumers"/>, with <see cref="AppServices"/>): the
///   mediator's request and notification handlers, the integration event handlers and the bus' message handlers of the
///   app's own types, each owned by a listed module.</item>
/// </list>
/// A type no listed module owns (shared code, the host's) is not checked by the first two rules.
/// </summary>
/// <example>
/// <code>
/// public sealed class ModuleTests : ConventionalModuleTests
/// {
///     protected override ModuleScope Modules { get; } = new([new OrdersModule(), new BillingModule()]);
///
///     protected override IReadOnlyCollection&lt;Assembly&gt; Assemblies { get; } = [typeof(OrdersModule).Assembly];
///
///     protected override IServiceCollection? AppServices()
///         =&gt; WebApplication.CreateBuilder().AddShop().Services;   // the host's own registration
/// }
/// </code>
/// </example>
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit discovers tests on public abstract bases via inheritance.")]
public abstract class ConventionalModuleTests
{
    private const string DbContextTypeName = "Microsoft.EntityFrameworkCore.DbContext";

    private static readonly HashSet<Type> HandlerContracts =
    [
        typeof(IRequestHandler<,>),
        typeof(IValueTaskRequestHandler<,>),
        typeof(IStreamRequestHandler<,>),
        typeof(INotificationHandler<>),
        typeof(IIntegrationEventHandler<>),
    ];

    // The bus' message handlers (Rebus), by name: this package doesn't reference the bus.
    private const string MessageHandlerContractName = "Rebus.Handlers.IHandleMessages`1";

    /// <summary>The app's modules.</summary>
    protected abstract ModuleScope Modules { get; }

    /// <summary>The assemblies the modules' types are in.</summary>
    protected abstract IReadOnlyCollection<Assembly> Assemblies { get; }

    /// <summary>
    /// The namespaces below a module's own that make its public surface, the only types of it another module may use:
    /// <c>Contracts</c> by default.
    /// </summary>
    protected virtual IReadOnlyList<string> PublicSurface { get; } = ["Contracts"];

    /// <summary>
    /// The app's registrations, as its host makes them (its modules, its mediator, its bus), for
    /// <see cref="AppContainer_Should_HoldOnlyItsModulesHandlersAndConsumers"/>; <see langword="null"/> (the default)
    /// skips that rule.
    /// </summary>
    protected virtual IServiceCollection? AppServices()
        => null;

    [SkippableFact]
    public virtual void Modules_Should_ReachAnotherModuleOnlyThroughItsPublicSurface()
    {
        var violations = new List<string>();
        foreach (var module in Modules.Modules)
        {
            var inside = OwnTypes(module)
                .Where(type => !IsPublicSurface(module, type))
                .Select(type => type.FullName!)
                .ToArray();
            violations.AddRange(TypesOfOtherModulesDependingOn(module, inside)
                .Select(type => $"{type.FullName} → reaches module '{module.Name}' beyond its public surface"));
        }

        violations.ShouldBeEmpty();
    }

    [SkippableFact]
    public virtual void Modules_Should_NotReferenceAnotherModulesDbContext()
    {
        var violations = new List<string>();
        foreach (var module in Modules.Modules)
        {
            var contexts = OwnTypes(module)
                .Where(IsDbContext)
                .Select(type => type.FullName!)
                .ToArray();
            violations.AddRange(TypesOfOtherModulesDependingOn(module, contexts)
                .Select(type => $"{type.FullName} → references module '{module.Name}''s DbContext"));
        }

        violations.ShouldBeEmpty();
    }

    [SkippableFact]
    public virtual void AppContainer_Should_HoldOnlyItsModulesHandlersAndConsumers()
    {
        var services = AppServices();
        Skip.If(services is null, "No app registrations to check: override AppServices().");

        var violations = services
            .Where(IsHandlerOrConsumer)
            .SelectMany(descriptor => AppTypesOf(descriptor.ImplementationType)
                .Where(type => !Modules.Owns(type))
                .Select(type => $"{type.FullName} → registered as {Describe(descriptor.ServiceType)}, and no listed module owns it"))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        violations.ShouldBeEmpty();
    }

    /// <summary>The types of the other modules that depend on one of <paramref name="dependencies"/>.</summary>
    private IEnumerable<Type> TypesOfOtherModulesDependingOn(
        IAppModule module,
        string[] dependencies)
    {
        if (dependencies.Length == 0)
            return [];

        var failing = Types
            .InAssemblies(Assemblies)
            .ShouldNot()
            .HaveDependencyOnAny(dependencies)
            .GetResult()
            .FailingTypes ?? [];
        return failing
            .Where(type => Modules.ModuleOf(type) is { } owner && !ReferenceEquals(owner, module))
            .OrderBy(type => type.FullName, StringComparer.Ordinal);
    }

    private IEnumerable<Type> OwnTypes(IAppModule module)
        => Assemblies
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => ReferenceEquals(Modules.ModuleOf(type), module));

    private bool IsPublicSurface(
        IAppModule module,
        Type type)
    {
        var name = type.Namespace ?? string.Empty;
        return module.Namespaces
            .SelectMany(prefix => PublicSurface.Select(surface => $"{prefix}.{surface}"))
            .Any(surface => name == surface || name.StartsWith(surface + ".", StringComparison.Ordinal));
    }

    private static bool IsDbContext(Type type)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (current.FullName == DbContextTypeName)
                return true;
        }

        return false;
    }

    private static bool IsHandlerOrConsumer(ServiceDescriptor descriptor)
    {
        var service = descriptor.ServiceType;
        return service.IsGenericType
            && (HandlerContracts.Contains(service.GetGenericTypeDefinition())
                || service.GetGenericTypeDefinition().FullName == MessageHandlerContractName);
    }

    // The app's own types a registration runs: its implementation, or the app's types a generic adapter of another
    // assembly (a saga's message handler) runs for.
    private IEnumerable<Type> AppTypesOf(Type? implementation)
    {
        if (implementation is null)
            return [];
        if (Assemblies.Contains(implementation.Assembly))
            return [implementation];

        return implementation.IsGenericType
            ? implementation.GenericTypeArguments.SelectMany(AppTypesOf)
            : [];
    }

    private static string Describe(Type serviceType)
        => serviceType.IsGenericType
            ? $"{serviceType.Name[..serviceType.Name.IndexOf('`', StringComparison.Ordinal)]}<{string.Join(", ", serviceType.GenericTypeArguments.Select(argument => argument.Name))}>"
            : serviceType.Name;
}
