using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Abstractions.Modules;
using Resrcify.SharedKernel.Abstractions.UnitOfWork;
using Resrcify.SharedKernel.Mediator.Behaviors;
using Resrcify.SharedKernel.Mediator.Configuration;
using Resrcify.SharedKernel.Mediator.Extensions;
using Resrcify.SharedKernel.Mediator.Modules;
using Resrcify.SharedKernel.Mediator.UnitTests.Modules.Billing;
using Resrcify.SharedKernel.Mediator.UnitTests.Modules.Orders;
using Resrcify.SharedKernel.Mediator.UnitTests.Modules.Shipping;
using Resrcify.SharedKernel.Mediator.UnitTests.Recorders;
using Resrcify.SharedKernel.Mediator.UnitTests.SampleBehaviors;
using Resrcify.SharedKernel.Results.Primitives;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Mediator.UnitTests.Modules;

/// <summary>
/// Modules placing their behaviors by name among the standard ones (<see cref="ModulePipeline"/>,
/// <see cref="IMediatorPipelineModule"/>, <see cref="MediatorConfiguration.AddModuleStandardBehaviors"/>), with the
/// orders an app of three modules relies on: game calls (a guest login after validation, a client version check inside
/// the non-concurrent lock, caching), a man-in-the-middle (its interception and per-call behaviors inside the unit of
/// work) and a database module (every command saved).
/// </summary>
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class ModulePipelineTests
{
    private static readonly System.Reflection.Assembly Assembly = typeof(ModulePipelineTests).Assembly;

    [Fact]
    public void AModulesBehaviors_TakeTheirPlacesAmongTheStandardOnes()
    {
        var services = new ServiceCollection();

        services.AddMediator(cfg => cfg.AddStandardBehaviors(GameCalls(new ModulePipeline()).Apply));

        Behaviors(services).ShouldBe(
        [
            typeof(LoggingPipelineBehavior<,>),
            typeof(ValidationPipelineBehavior<,>),
            typeof(GuestAuthBehavior<,>),
            typeof(NonConcurrentPipelineBehavior<,>),
            typeof(ClientVersionBehavior<,>),
            typeof(CachingPipelineBehavior<,>),
        ]);
    }

    [Fact]
    public void AModulesBehaviors_AfterAnAnchor_KeepTheOrderGiven()
    {
        var services = new ServiceCollection();

        services.AddMediator(cfg => cfg.AddStandardBehaviors(ManInTheMiddle(new ModulePipeline()).Apply));

        Behaviors(services).ShouldBe(
        [
            typeof(LoggingPipelineBehavior<,>),
            typeof(ValidationPipelineBehavior<,>),
            typeof(UnitOfWorkPipelineBehavior<,>),
            typeof(InterceptBehavior<,>),
            typeof(FirstCallBehavior<,>),
            typeof(SecondCallBehavior<,>),
        ]);
    }

    [Fact]
    public void TwoModulesBehaviors_EachKeepTheirPlaces()
    {
        var services = new ServiceCollection();
        var pipeline = new ModulePipeline();
        GameCalls(pipeline);
        ManInTheMiddle(pipeline);
        pipeline.Use(StandardBehavior.UnitOfWork);

        services.AddMediator(cfg => cfg.AddStandardBehaviors(pipeline.Apply));

        Behaviors(services).ShouldBe(
        [
            typeof(LoggingPipelineBehavior<,>),
            typeof(ValidationPipelineBehavior<,>),
            typeof(GuestAuthBehavior<,>),
            typeof(NonConcurrentPipelineBehavior<,>),
            typeof(ClientVersionBehavior<,>),
            typeof(UnitOfWorkPipelineBehavior<,>),
            typeof(InterceptBehavior<,>),
            typeof(FirstCallBehavior<,>),
            typeof(SecondCallBehavior<,>),
            typeof(CachingPipelineBehavior<,>),
        ]);
    }

    [Fact]
    public void AddModuleStandardBehaviors_AsksEachModule_InTheListsOrder_InAnAppHostingThem()
    {
        var modules = new ModuleScope(
        [
            new GameCallsModule(),
            new ManInTheMiddleModule(),
            new DatabaseModule(),
        ]);
        var services = new ServiceCollection();
        services.AddModuleScope(modules);

        services.AddMediator(cfg => cfg.AddModuleStandardBehaviors(modules));

        Behaviors(services).ShouldBe(
        [
            typeof(ModuleLogScopePipelineBehavior<,>),
            typeof(LoggingPipelineBehavior<,>),
            typeof(ValidationPipelineBehavior<,>),
            typeof(GuestAuthBehavior<,>),
            typeof(NonConcurrentPipelineBehavior<,>),
            typeof(ClientVersionBehavior<,>),
            typeof(ModuleUnitOfWorkPipelineBehavior<,>),
            typeof(InterceptBehavior<,>),
            typeof(FirstCallBehavior<,>),
            typeof(SecondCallBehavior<,>),
            typeof(CachingPipelineBehavior<,>),
        ]);
    }

    [Fact]
    public void AddModuleStandardBehaviors_WithoutTheModulesThatAskForThem_LeavesTheStandardBehaviorsOut()
    {
        var modules = new ModuleScope([new GameCallsModule(), new PlainModule()]);
        var services = new ServiceCollection();

        services.AddMediator(cfg => cfg.AddModuleStandardBehaviors(modules));

        Behaviors(services).ShouldBe(
        [
            typeof(LoggingPipelineBehavior<,>),
            typeof(ValidationPipelineBehavior<,>),
            typeof(GuestAuthBehavior<,>),
            typeof(NonConcurrentPipelineBehavior<,>),
            typeof(ClientVersionBehavior<,>),
            typeof(CachingPipelineBehavior<,>),
        ]);
    }

    [Fact]
    public void AnAppWhoseModulesAskForNothing_RunsLoggingAndValidation_Only()
    {
        var modules = new ModuleScope([new PlainModule()]);
        var services = new ServiceCollection();

        services.AddMediator(cfg => cfg.AddModuleStandardBehaviors(modules));

        Behaviors(services).ShouldBe(
        [
            typeof(LoggingPipelineBehavior<,>),
            typeof(ValidationPipelineBehavior<,>),
        ]);
    }

    [Fact]
    public void BehaviorsPlacedAtOneAnchor_RunInTheModulesOrder()
    {
        var shippingFirst = new ServiceCollection();
        var billingFirst = new ServiceCollection();

        var shipping = new AnchoredModule("Shipping", typeof(FirstCallBehavior<,>));
        var billing = new AnchoredModule("Billing", typeof(SecondCallBehavior<,>));

        shippingFirst.AddMediator(cfg => cfg.AddModuleStandardBehaviors(new ModuleScope([shipping, billing])));
        billingFirst.AddMediator(cfg => cfg.AddModuleStandardBehaviors(new ModuleScope([billing, shipping])));

        Behaviors(shippingFirst).ShouldBe(
        [
            typeof(LoggingPipelineBehavior<,>),
            typeof(FirstCallBehavior<,>),
            typeof(SecondCallBehavior<,>),
            typeof(ValidationPipelineBehavior<,>),
        ]);
        Behaviors(billingFirst).ShouldBe(
        [
            typeof(LoggingPipelineBehavior<,>),
            typeof(SecondCallBehavior<,>),
            typeof(FirstCallBehavior<,>),
            typeof(ValidationPipelineBehavior<,>),
        ]);
    }

    [Fact]
    public void AModulesAppendedBehaviors_StillRunAfterThePlacedOnes()
    {
        var modules = new ModuleScope([new GameCallsModule(), new AppendingModule()]);
        var services = new ServiceCollection();
        services.AddModuleScope(modules);

        services.AddMediator(cfg => cfg.AddModuleStandardBehaviors(modules));

        Behaviors(services).TakeLast(2).ShouldBe(
        [
            typeof(CachingPipelineBehavior<,>),
            typeof(BillingBehavior<,>),
        ]);
    }

    [Fact]
    public async Task ACommand_RunsThroughTheBehaviorsInTheirPlaces()
    {
        var log = new CallLog();
        var modules = new ModuleScope(
        [
            new GameCallsModule(),
            new ManInTheMiddleModule(),
            new DatabaseModule(),
        ]);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(log);
        services.AddModuleScope(modules);
        services.AddScoped<IUnitOfWork>(_ => new RecordingUnitOfWork("app", log));
        services.AddMediator(cfg => cfg
            .RegisterServicesFromAssemblies(modules.Owns, Assembly)
            .AddModuleStandardBehaviors(modules));
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        await using var scope = provider.CreateAsyncScope();

        var result = await scope.ServiceProvider
            .GetRequiredService<ISender>()
            .Send(new PlaceOrder("book"), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        log.Calls.ShouldBe(
        [
            "guest auth",
            "client version",
            "intercept",
            "first call",
            "second call",
            "handle PlaceOrder",
            "saved by app",
        ]);
    }

    [Fact]
    public void Use_RefusesAValueThatIsNoStandardBehavior()
        => Should.Throw<ArgumentOutOfRangeException>(() => new ModulePipeline().Use((StandardBehavior)99));

    [Fact]
    public void InsertAfter_RefusesATypeThatCantRunAmongTheStandardBehaviors_WhenTheModuleAsks()
    {
        var pipeline = new ModulePipeline();

        Should.Throw<ArgumentException>(() => pipeline.InsertAfter(StandardBehavior.Validation, typeof(string)));
        Should.Throw<ArgumentException>(() => pipeline.InsertBefore(
            StandardBehavior.Validation,
            typeof(GuestAuthBehavior<PlaceOrder, Result>)));
        Should.Throw<ArgumentOutOfRangeException>(() => pipeline.InsertAfter(
            (StandardBehavior)99,
            typeof(GuestAuthBehavior<,>)));
    }

    [Fact]
    public void AddModuleStandardBehaviors_RefusesNoScope()
        => Should.Throw<ArgumentNullException>(() => new MediatorConfiguration().AddModuleStandardBehaviors(null!));

    private static ModulePipeline GameCalls(ModulePipeline pipeline)
        => pipeline
            .Use(StandardBehavior.NonConcurrent)
            .Use(StandardBehavior.Caching)
            .InsertAfter(StandardBehavior.Validation, typeof(GuestAuthBehavior<,>))
            .InsertAfter(StandardBehavior.NonConcurrent, typeof(ClientVersionBehavior<,>));

    private static ModulePipeline ManInTheMiddle(ModulePipeline pipeline)
        => pipeline
            .Use(StandardBehavior.UnitOfWork)
            .InsertAfter(
                StandardBehavior.UnitOfWork,
                typeof(InterceptBehavior<,>),
                typeof(FirstCallBehavior<,>),
                typeof(SecondCallBehavior<,>));

    private static List<Type?> Behaviors(IServiceCollection services)
        => [.. services
            .Where(descriptor => descriptor.ServiceType == typeof(IPipelineBehavior<,>))
            .Select(descriptor => descriptor.ImplementationType)];

    private sealed class GameCallsModule
        : IMediatorPipelineModule
    {
        public string Name => "GameCalls";

        public IReadOnlyList<string> Namespaces { get; } = [typeof(ShipOrder).Namespace!];

        public void ConfigurePipeline(ModulePipeline pipeline)
            => GameCalls(pipeline);
    }

    private sealed class ManInTheMiddleModule
        : IMediatorPipelineModule
    {
        public string Name => "ManInTheMiddle";

        public IReadOnlyList<string> Namespaces { get; } = [typeof(PlaceOrder).Namespace!];

        public void ConfigurePipeline(ModulePipeline pipeline)
            => ManInTheMiddle(pipeline);
    }

    /// <summary>A module owning no types that asks for the unit of work: every command saves.</summary>
    private sealed class DatabaseModule
        : IMediatorPipelineModule
    {
        public string Name => "Database";

        public IReadOnlyList<string> Namespaces { get; } = [];

        public void ConfigurePipeline(ModulePipeline pipeline)
            => pipeline.Use(StandardBehavior.UnitOfWork);
    }

    private sealed class AnchoredModule(
        string name,
        Type behaviorType)
        : IMediatorPipelineModule
    {
        public string Name { get; } = name;

        public IReadOnlyList<string> Namespaces { get; } = [];

        public void ConfigurePipeline(ModulePipeline pipeline)
            => pipeline.InsertBefore(StandardBehavior.Validation, behaviorType);
    }

    /// <summary>A module that appends its behavior after the app's (<see cref="IMediatorModule"/>).</summary>
    private sealed class AppendingModule
        : IMediatorModule
    {
        public string Name => "Billing";

        public IReadOnlyList<string> Namespaces { get; } = [typeof(ChargeCard).Namespace!];

        public void ConfigureMediator(ModuleBehaviors behaviors)
            => behaviors.AddOpenBehavior(typeof(BillingBehavior<,>));
    }

    /// <summary>A module with no mediator hook.</summary>
    private sealed class PlainModule
        : IAppModule
    {
        public string Name => "Plain";

        public IReadOnlyList<string> Namespaces { get; } = [];
    }
}
