using System;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Resrcify.SharedKernel.MessageBus.Extensions;
using Resrcify.SharedKernel.Sagas.Data;
using Resrcify.SharedKernel.Sagas.Definitions;
using Resrcify.SharedKernel.Sagas.Extensions;
using Resrcify.SharedKernel.Sagas.Runtime;
using Resrcify.SharedKernel.Sagas.UnitTests.Fixtures;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Sagas.UnitTests.Extensions;

public sealed class SagaMessageBusBuilderExtensionsTests
{
    [Fact]
    public void AddSagas_CalledTwice_FailsAtRegistration()
    {
        var services = new ServiceCollection();

        var failure = Should.Throw<InvalidOperationException>(() => services.AddMessageBus(bus => bus
            .WithInputQueue("orders")
            .AddSagas<OrdersDb>(sagas => sagas.AddSaga<OrderSaga, OrderData, OrderState>("order"))
            .AddSagas<OrdersDb>(sagas => sagas.AddSaga<ShipmentSaga, ShipmentData, OrderState>("shipment"))));

        failure.Message.ShouldContain("once per bus");
    }

    [Fact]
    public void AddSaga_OfAMessageTypeAnotherSagaHandles_FailsAtRegistration()
    {
        // Rebus runs every handler of a message before any saga is saved: two sagas would save each other's work.
        var services = new ServiceCollection();

        var failure = Should.Throw<InvalidOperationException>(() => services.AddMessageBus(bus => bus
            .WithInputQueue("orders")
            .AddSagas<OrdersDb>(sagas => sagas
                .AddSaga<OrderSaga, OrderData, OrderState>("order")
                .AddSaga<ShipmentSaga, ShipmentData, OrderState>("shipment"))));

        failure.Message.ShouldContain(nameof(OrderPlaced));
    }

    private sealed class OrdersDb(DbContextOptions<OrdersDb> options)
        : DbContext(options);

    private sealed class ShipmentData : SagaData<OrderState>
    {
        public Guid OrderId { get; set; }
    }

    // Starts on the order saga's OrderPlaced too.
    private sealed class ShipmentSaga : StateMachineSaga<ShipmentData, OrderState>
    {
        protected override void Define(SagaDefinition<ShipmentData, OrderState> saga)
        {
            saga.Correlate<OrderPlaced>(message => message.OrderId, data => data.OrderId);
            saga.Initially(
                saga.When<OrderPlaced>()
                    .TransitionTo(OrderState.Cancelled)
                    .Finish());
        }
    }
}
