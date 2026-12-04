using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Abstractions.MessageBus;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Sagas.Data;
using Resrcify.SharedKernel.Sagas.Definitions;
using Resrcify.SharedKernel.Sagas.IntegrationTests.Modules.Orders.Contracts;
using Resrcify.SharedKernel.Sagas.Runtime;
using Resrcify.SharedKernel.Web.Modules;

namespace Resrcify.SharedKernel.Sagas.IntegrationTests.Modules.Shipping;

/// <summary>A command of the Shipping module, which the test app doesn't list.</summary>
internal sealed record ShipOrderCommand(Guid OrderId)
    : ICommand;

internal sealed class ShipOrderCommandHandler
    : ICommandHandler<ShipOrderCommand>
{
    public Task<Result> Handle(
        ShipOrderCommand request,
        CancellationToken cancellationToken)
        => Task.FromResult(Result.Success());
}

/// <summary>The Shipping module's consumer: never registered, so it never consumes.</summary>
internal sealed class ShipPlacedOrderHandler
    : IIntegrationEventHandler<OrderPlacedIntegrationEvent>
{
    public Task<Result> HandleAsync(
        OrderPlacedIntegrationEvent integrationEvent,
        CancellationToken cancellationToken)
        => Task.FromResult(Result.Success());
}

internal enum ShippingState
{
    None,
    Started,
}

internal sealed class ShipmentProgress
    : SagaData<ShippingState>
{
    public Guid OrderId { get; set; }
}

internal sealed record StartShipping(Guid OrderId);

/// <summary>The Shipping module's saga: the app registers it, and it is left out (no listed module owns it).</summary>
internal sealed class ShippingSaga
    : StateMachineSaga<ShipmentProgress, ShippingState>
{
    protected override void Define(SagaDefinition<ShipmentProgress, ShippingState> saga)
    {
        saga.Correlate<StartShipping>(message => message.OrderId, data => data.OrderId);
        saga.Initially(
            saga.When<StartShipping>()
                .TransitionTo(ShippingState.Started));
        saga.During(ShippingState.Started,
            saga.When<StartShipping>().Ignore());
    }
}

/// <summary>The Shipping module, which the test app doesn't list.</summary>
internal sealed class ShippingModule
    : IWebAppModule
{
    public string Name => "Shipping";

    public IReadOnlyList<string> Namespaces { get; } = [typeof(ShippingModule).Namespace!];

    public void Register(IHostApplicationBuilder builder)
        => throw new InvalidOperationException("The test app doesn't list the Shipping module.");

    public void Map(IEndpointRouteBuilder endpoints)
        => throw new InvalidOperationException("The test app doesn't list the Shipping module.");
}
