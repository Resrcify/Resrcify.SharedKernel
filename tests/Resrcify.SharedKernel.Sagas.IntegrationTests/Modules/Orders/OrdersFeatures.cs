using System;
using System.Threading;
using System.Threading.Tasks;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Abstractions.MessageBus;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Sagas.IntegrationTests.Modules.Orders.Contracts;

namespace Resrcify.SharedKernel.Sagas.IntegrationTests.Modules.Orders;

/// <summary>Places an order: saved by the Orders module's unit of work, with its domain event in the module's outbox.</summary>
internal sealed record PlaceOrderCommand(Guid OrderId, decimal Total)
    : ICommand;

internal sealed class PlaceOrderCommandHandler(OrdersDbContext context)
    : ICommandHandler<PlaceOrderCommand>
{
    public Task<Result> Handle(
        PlaceOrderCommand request,
        CancellationToken cancellationToken)
    {
        context.Orders.Add(ShopOrder.Place(request.OrderId, request.Total));
        return Task.FromResult(Result.Success());
    }
}

/// <summary>Out of the Orders outbox: tells the other modules, on the bus.</summary>
internal sealed class OrderPlacedHandler(IEventBus bus)
    : IDomainEventHandler<OrderPlaced>
{
    public Task Handle(
        OrderPlaced notification,
        CancellationToken cancellationToken)
        => bus.PublishAsync(new OrderPlacedIntegrationEvent(notification.OrderId, notification.Total), cancellationToken);
}
