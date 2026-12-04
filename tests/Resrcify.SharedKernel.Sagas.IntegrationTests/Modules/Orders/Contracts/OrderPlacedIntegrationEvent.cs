using System;

namespace Resrcify.SharedKernel.Sagas.IntegrationTests.Modules.Orders.Contracts;

/// <summary>The Orders module's public contract: an order was placed (published on the bus, through its outbox).</summary>
internal sealed record OrderPlacedIntegrationEvent(Guid OrderId, decimal Total);
