using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentValidation;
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

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class ModuleMediatorRegistrationTests
{
    private static readonly System.Reflection.Assembly Assembly = typeof(ModuleMediatorRegistrationTests).Assembly;

    [Fact]
    public void RegisterServicesFromAssemblies_WithAFilter_RegistersTheHandlersValidatorsAndStepsItAccepts_Only()
    {
        var services = new ServiceCollection();
        var modules = Scope(new OrdersModule());

        services.AddMediator(cfg => cfg.RegisterServicesFromAssemblies(modules.Owns, Assembly));

        ImplementationsOf(services, typeof(IRequestHandler<PlaceOrder, Result>)).ShouldBe([typeof(PlaceOrderHandler)]);
        ImplementationsOf(services, typeof(IRequestHandler<ShipOrder, Result>)).ShouldBeEmpty();
        ImplementationsOf(services, typeof(IRequestHandler<ChargeCard, Result>)).ShouldBeEmpty();
        ImplementationsOf(services, typeof(IValidator<PlaceOrder>)).ShouldBe([typeof(PlaceOrderValidator)]);
        ImplementationsOf(services, typeof(IValidator<ShipOrder>)).ShouldBeEmpty();
        services.ShouldContain(descriptor => descriptor.ServiceType == typeof(PriceOrderStep));
        services.ShouldNotContain(descriptor => descriptor.ServiceType == typeof(RouteShipmentStep));
    }

    [Fact]
    public void RegisterServicesFromAssemblies_WithAFilter_AndAgainWithout_ScansTheAssemblyWhole()
    {
        var services = new ServiceCollection();
        var modules = Scope(new OrdersModule());

        services.AddMediator(cfg => cfg
            .RegisterServicesFromAssemblies(modules.Owns, Assembly)
            .RegisterServicesFromAssemblies(Assembly));

        ImplementationsOf(services, typeof(IRequestHandler<ShipOrder, Result>)).ShouldBe([typeof(ShipOrderHandler)]);
    }

    [Fact]
    public void TheBehaviorCheck_LooksAtTheRequestsTheFilterAccepts_Only()
    {
        var requests = BehaviorCheck.HandledRequests(
            [Assembly],
            type => type.Namespace == typeof(PlaceOrder).Namespace);

        requests.ShouldBe([(typeof(PlaceOrder), BehaviorCheck.PipelineKind.Task)]);
    }

    [Fact]
    public async Task EachModulesBehaviors_RunAfterTheAppsOwn_InTheListsOrder()
    {
        var log = new CallLog();
        await using var provider = Build(
            log,
            Scope(new OrdersModule(), new BillingModule()),
            cfg => cfg.AddOpenBehavior(typeof(HostBehavior<,>)));

        await SendAsync(provider, new PlaceOrder("book"));

        log.Calls.ShouldBe(["host", "orders", "billing", "handle PlaceOrder"]);
    }

    [Fact]
    public async Task EachModulesBehaviors_StayAfterTheAppsOwn_WhenTheAppCallsAddMediatorAgain()
    {
        var log = new CallLog();
        var modules = Scope(new OrdersModule(), new BillingModule());
        var services = Services(log, modules);
        services.AddMediator(cfg => cfg
            .RegisterServicesFromAssemblies(modules.Owns, Assembly)
            .AddOpenBehavior(typeof(HostBehavior<,>)));
        services.AddMediator(cfg => cfg.AddOpenBehavior(typeof(SecondHostBehavior<,>)));
        await using var provider = services.BuildServiceProvider();

        await SendAsync(provider, new PlaceOrder("book"));

        log.Calls.ShouldBe(["host", "second host", "orders", "billing", "handle PlaceOrder"]);
    }

    [Fact]
    public void WithoutModules_TheStandardUnitOfWorkBehaviorsAreRegistered()
    {
        var services = new ServiceCollection();

        services.AddMediator(cfg => cfg.AddStandardBehaviors());

        var behaviors = ImplementationsOf(services, typeof(IPipelineBehavior<,>));
        behaviors.ShouldContain(typeof(UnitOfWorkPipelineBehavior<,>));
        behaviors.ShouldContain(typeof(TransactionPipelineBehavior<,>));
    }

    [Fact]
    public void WithModules_TheUnitOfWorkBehaviorsAreTheModuleAwareOnes()
    {
        var services = new ServiceCollection();
        var modules = Scope(new OrdersModule());
        services.AddModuleScope(modules);

        services.AddMediator(cfg => cfg
            .RegisterServicesFromAssemblies(modules.Owns, Assembly)
            .AddStandardBehaviors());

        var behaviors = ImplementationsOf(services, typeof(IPipelineBehavior<,>));
        behaviors.ShouldContain(typeof(ModuleUnitOfWorkPipelineBehavior<,>));
        behaviors.ShouldContain(typeof(ModuleTransactionPipelineBehavior<,>));
        behaviors.ShouldNotContain(typeof(UnitOfWorkPipelineBehavior<,>));
        behaviors.ShouldNotContain(typeof(TransactionPipelineBehavior<,>));
    }

    [Fact]
    public async Task ACommand_IsSavedByItsModulesUnitOfWork_WhenTheModuleHasOne_ElseByTheAppsOne()
    {
        var log = new CallLog();
        await using var provider = Build(
            log,
            Scope(new OrdersModule(), new BillingModule()),
            cfg => cfg.AddStandardBehaviors(standard => standard.Without(StandardBehavior.Logging)),
            services => AddUnitsOfWork(services, log));

        await SendAsync(provider, new PlaceOrder("book"));
        await SendAsync(provider, new ChargeCard());

        log.Calls.ShouldBe(
        [
            "orders", "billing", "handle PlaceOrder", "saved by Orders",
            "orders", "billing", "handle ChargeCard", "saved by app",
        ]);
    }

    [Fact]
    public async Task ACommand_WithoutAUnitOfWork_FailsNamingItsModule()
    {
        var log = new CallLog();
        await using var provider = Build(
            log,
            Scope(new BillingModule()),
            cfg => cfg.AddStandardBehaviors(standard => standard.Without(StandardBehavior.Logging)));

        var failure = await Should.ThrowAsync<InvalidOperationException>(() => SendAsync(provider, new ChargeCard()));

        failure.Message.ShouldContain("'Billing' has no database");
    }

    [Fact]
    public async Task ATransactionalCommand_RunsInItsModulesUnitOfWorksTransaction()
    {
        var log = new CallLog();
        await using var provider = Build(
            log,
            Scope(new OrdersModule()),
            cfg => cfg.AddStandardBehaviors(standard => standard.Without(StandardBehavior.Logging)),
            services => AddUnitsOfWork(services, log));
        await using var scope = provider.CreateAsyncScope();
        var transaction = scope.ServiceProvider
            .GetServices<IPipelineBehavior<ArchiveOrders, Result>>()
            .OfType<TransactionPipelineBehavior<ArchiveOrders, Result>>()
            .ShouldHaveSingleItem();

        await transaction.Handle(new ArchiveOrders(), _ => Task.FromResult(Result.Success()), CancellationToken.None);

        log.Calls.ShouldBe(["transaction by Orders"]);
    }

    private static void AddUnitsOfWork(
        IServiceCollection services,
        CallLog log)
    {
        services.AddKeyedScoped<IUnitOfWork>("Orders", (_, _) => new RecordingUnitOfWork("Orders", log));
        services.AddScoped<IUnitOfWork>(_ => new RecordingUnitOfWork("app", log));
    }

    private static ModuleScope Scope(params IAppModule[] modules)
        => new(modules);

    private static ServiceCollection Services(
        CallLog log,
        ModuleScope modules)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(log);
        services.AddModuleScope(modules);
        return services;
    }

    private static ServiceProvider Build(
        CallLog log,
        ModuleScope modules,
        Action<MediatorConfiguration> configure,
        Action<IServiceCollection>? more = null)
    {
        var services = Services(log, modules);
        more?.Invoke(services);
        services.AddMediator(cfg =>
        {
            cfg.RegisterServicesFromAssemblies(modules.Owns, Assembly);
            configure(cfg);
        });
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private static async Task SendAsync(
        ServiceProvider provider,
        IRequest<Result> request)
    {
        await using var scope = provider.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<ISender>().Send(request, CancellationToken.None);
        result.IsSuccess.ShouldBeTrue();
    }

    private static List<Type?> ImplementationsOf(
        IServiceCollection services,
        Type serviceType)
        => [.. services
            .Where(descriptor => descriptor.ServiceType == serviceType)
            .Select(descriptor => descriptor.ImplementationType)];

    private sealed class OrdersModule
        : IMediatorModule
    {
        public string Name => "Orders";

        public IReadOnlyList<string> Namespaces { get; } = [typeof(PlaceOrder).Namespace!];

        public void ConfigureMediator(ModuleBehaviors behaviors)
            => behaviors.AddOpenBehavior(typeof(OrdersBehavior<,>));
    }

    private sealed class BillingModule
        : IMediatorModule
    {
        public string Name => "Billing";

        public IReadOnlyList<string> Namespaces { get; } = [typeof(ChargeCard).Namespace!];

        public void ConfigureMediator(ModuleBehaviors behaviors)
            => behaviors.AddOpenBehavior(typeof(BillingBehavior<,>));
    }
}
