using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Rebus.Handlers;
using Resrcify.SharedKernel.Abstractions.Modules;
using Resrcify.SharedKernel.Abstractions.UnitOfWork;
using Resrcify.SharedKernel.MessageBus.Extensions;
using Resrcify.SharedKernel.Sagas.Extensions;
using Resrcify.SharedKernel.Sagas.UnitTests.Fixtures;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Sagas.UnitTests.Extensions;

public sealed class ModuleSagasTests
{
    private static readonly string FixturesNamespace = typeof(OrderSaga).Namespace!;

    [Fact]
    public void AddSaga_OfAListedModule_IsRegistered()
    {
        var services = Services(ownedNamespace: FixturesNamespace);

        services.AddMessageBus(bus => bus
            .WithInputQueue("orders")
            .AddSagas<OrdersModuleDb>(sagas => sagas.AddSaga<OrderSaga, OrderData, OrderState>("order")));

        services.ShouldContain(descriptor => descriptor.ServiceType == typeof(IHandleMessages<OrderPlaced>));
    }

    [Fact]
    public void AddSaga_NoListedModuleOwns_IsNotRegistered()
    {
        var services = Services(ownedNamespace: "Shop.Elsewhere");

        services.AddMessageBus(bus => bus
            .WithInputQueue("orders")
            .AddSagas<OrdersModuleDb>(sagas => sagas.AddSaga<OrderSaga, OrderData, OrderState>("order")));

        services.ShouldNotContain(descriptor => descriptor.ServiceType == typeof(IHandleMessages<OrderPlaced>));
        services.ShouldNotContain(descriptor => descriptor.ServiceType == typeof(OrderSaga));
    }

    [Fact]
    public void AddSaga_OfAModuleWithItsOwnDatabase_StoredInAnotherContext_FailsAtRegistration()
    {
        var services = Services(ownedNamespace: FixturesNamespace);
        services.AddKeyedScoped<IUnitOfWork>("Orders", (_, _) => throw new NotSupportedException());

        var failure = Should.Throw<InvalidOperationException>(() => services.AddMessageBus(bus => bus
            .WithInputQueue("orders")
            .AddSagas<AppDb>(sagas => sagas.AddSaga<OrderSaga, OrderData, OrderState>("order"))));

        failure.Message.ShouldContain("which has its own database");
    }

    [Fact]
    public void AddSaga_OfAModuleWithItsOwnDatabase_StoredInIt_IsRegistered()
    {
        var services = Services(ownedNamespace: FixturesNamespace);
        services.AddKeyedScoped<IUnitOfWork>("Orders", (_, _) => throw new NotSupportedException());

        services.AddMessageBus(bus => bus
            .WithInputQueue("orders")
            .AddSagas<OrdersModuleDb>(sagas => sagas.AddSaga<OrderSaga, OrderData, OrderState>("order")));

        services.ShouldContain(descriptor => descriptor.ServiceType == typeof(IHandleMessages<OrderPlaced>));
    }

    private static ServiceCollection Services(string ownedNamespace)
    {
        var services = new ServiceCollection();
        services.AddModuleScope(new ModuleScope([new OrdersModule(ownedNamespace)]));
        return services;
    }

    private sealed class OrdersModule(string ownedNamespace)
        : IAppModule
    {
        public string Name => "Orders";

        public IReadOnlyList<string> Namespaces { get; } = [ownedNamespace];
    }

    private sealed class AppDb(DbContextOptions<AppDb> options)
        : DbContext(options);
}
