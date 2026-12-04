using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Rebus.Handlers;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Abstractions.MessageBus;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Sagas.IntegrationTests.Fixtures;
using Resrcify.SharedKernel.Sagas.IntegrationTests.Modules.Billing;
using Resrcify.SharedKernel.Sagas.IntegrationTests.Modules.Orders;
using Resrcify.SharedKernel.Sagas.IntegrationTests.Modules.Orders.Contracts;
using Resrcify.SharedKernel.Sagas.IntegrationTests.Modules.Shipping;
using Resrcify.SharedKernel.Sagas.Storage;
using Resrcify.SharedKernel.UnitOfWork.Outbox;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Sagas.IntegrationTests.Modules;

/// <summary>
/// An app of modules on real PostgreSQL and the in-memory bus: each module's database in its own schema, a command saved
/// by its module's unit of work and its outbox message delivered to the other module, a module the app doesn't list
/// left out entirely, and a module's saga stored in its schema.
/// </summary>
public sealed class ModuleAppTests(PostgresFixture postgres)
    : IClassFixture<PostgresFixture>
{
    [Fact]
    public async Task EachModulesDatabase_IsInItsOwnSchema_TheOutboxTheSagasAndTheMigrationsHistoryIncluded()
    {
        await using var app = await ModuleTestHost.StartAsync(postgres);

        var tables = await app.TablesAsync();

        tables.ShouldContain("orders.ShopOrders");
        tables.ShouldContain("orders.OutboxMessages");
        tables.ShouldContain("orders.SagaInstances");
        tables.ShouldContain("orders.Fulfilments");
        tables.ShouldContain("billing.Invoices");
        tables.ShouldContain("billing.OutboxMessages");
        tables.ShouldNotContain(table => table.StartsWith("public.", StringComparison.Ordinal));
        tables.ShouldNotContain("billing.SagaInstances");
    }

    [Fact]
    public async Task ACommand_IsSavedByItsModulesUnitOfWork_AndItsOutboxMessageIsDeliveredToTheOtherModule()
    {
        await using var app = await ModuleTestHost.StartAsync(postgres);
        var orderId = Guid.NewGuid();

        await app.SendAsync(new PlaceOrderCommand(orderId, 42m));

        (await app.ReadAsync<OrdersDbContext, int>(orders => orders.Orders.CountAsync(order => order.Id == orderId))).ShouldBe(1);
        (await app.ReadAsync<OrdersDbContext, int>(orders => orders.Set<OutboxMessage>().CountAsync())).ShouldBe(1);
        (await app.ReadAsync<BillingDbContext, int>(billing => billing.Set<OutboxMessage>().CountAsync())).ShouldBe(0);

        await app.DrainOrdersOutboxAsync();

        await app.WaitForCountAsync<BillingDbContext>(
            billing => billing.Invoices.CountAsync(invoice => invoice.OrderId == orderId && invoice.Amount == 42m),
            1);
        (await app.ReadAsync<OrdersDbContext, int>(orders => orders.Set<OutboxMessage>().CountAsync(message => message.ProcessedOnUtc == null)))
            .ShouldBe(0);
    }

    [Fact]
    public async Task AnotherModulesCommand_IsSavedByThatModulesUnitOfWork()
    {
        await using var app = await ModuleTestHost.StartAsync(postgres);
        var orderId = Guid.NewGuid();

        await app.SendAsync(new CreateInvoiceCommand(orderId, 7m));

        (await app.ReadAsync<BillingDbContext, int>(billing => billing.Invoices.CountAsync(invoice => invoice.OrderId == orderId))).ShouldBe(1);
        (await app.ReadAsync<OrdersDbContext, int>(orders => orders.Orders.CountAsync())).ShouldBe(0);
    }

    [Fact]
    public async Task AModuleTheAppDoesNotList_HasNoHandlersConsumersOrSagas()
    {
        await using var app = await ModuleTestHost.StartAsync(postgres);
        await using var scope = app.Services.CreateAsyncScope();

        scope.ServiceProvider.GetService<IRequestHandler<ShipOrderCommand, Result>>().ShouldBeNull();
        scope.ServiceProvider.GetService<IRequestHandler<PlaceOrderCommand, Result>>().ShouldNotBeNull();
        scope.ServiceProvider
            .GetServices<IIntegrationEventHandler<OrderPlacedIntegrationEvent>>()
            .ShouldHaveSingleItem()
            .ShouldBeOfType<InvoicePlacedOrderHandler>();
        app.Registrations.ShouldNotContain(descriptor => descriptor.ServiceType == typeof(IHandleMessages<StartShipping>));
        app.Registrations.ShouldContain(descriptor => descriptor.ServiceType == typeof(IHandleMessages<StartFulfilment>));
        app.Registrations
            .Where(descriptor => descriptor.ImplementationType is { } type
                && type.Namespace == typeof(ShippingModule).Namespace)
            .ShouldBeEmpty();
    }

    [Fact]
    public async Task AModulesSaga_IsStoredInItsModulesSchema()
    {
        await using var app = await ModuleTestHost.StartAsync(postgres);
        var orderId = Guid.NewGuid();

        await app.SendLocalAsync(new StartFulfilment(orderId));

        await app.WaitForCountAsync<OrdersDbContext>(
            orders => orders.Set<Fulfilment>().CountAsync(fulfilment => fulfilment.OrderId == orderId),
            1);
        (await app.ReadAsync<OrdersDbContext, int>(orders => orders.Set<SagaInstance>()
                .CountAsync(saga => saga.SagaType == "fulfilment" && saga.State == nameof(FulfilmentState.Picking))))
            .ShouldBe(1);
    }
}
