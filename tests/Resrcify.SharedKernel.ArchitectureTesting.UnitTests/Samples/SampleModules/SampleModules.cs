using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Samples.SampleModules.Orders;
using Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Samples.SampleModules.Orders.Contracts;
using Resrcify.SharedKernel.Results.Primitives;

#pragma warning disable IDE0130 // Each sample module is a namespace of its own, all in one file.
namespace Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Samples.SampleModules.Orders.Contracts
{
    /// <summary>The Orders sample module's public surface: what other modules may use.</summary>
    internal sealed record OrderPlacedContract(Guid OrderId);
}

namespace Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Samples.SampleModules.Orders
{
    /// <summary>Inside the Orders sample module: no other module may use it.</summary>
    internal sealed class OrderLine
    {
        public int Quantity { get; set; }
    }

    /// <summary>The Orders sample module's DbContext.</summary>
    internal sealed class OrdersSampleDbContext(DbContextOptions<OrdersSampleDbContext> options)
        : DbContext(options);

    internal sealed record PlaceSampleOrderCommand
        : ICommand;

    internal sealed class PlaceSampleOrderCommandHandler
        : ICommandHandler<PlaceSampleOrderCommand>
    {
        public Task<Result> Handle(
            PlaceSampleOrderCommand request,
            CancellationToken cancellationToken)
            => Task.FromResult(Result.Success());
    }
}

namespace Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Samples.SampleModules.Billing
{
    /// <summary>The Billing sample module: it uses the Orders module's contract only.</summary>
    internal sealed class BillsPlacedOrders
    {
        public OrderPlacedContract? Last { get; set; }
    }
}

namespace Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Samples.SampleModules.Shipping
{
    /// <summary>The Shipping sample module: it reaches into the Orders module, past its contract.</summary>
    internal sealed class ShipsOrderLines
    {
        public OrderLine? Line { get; set; }
    }

    /// <summary>It reads the Orders module's DbContext.</summary>
    internal sealed class ReadsOrdersDatabase(OrdersSampleDbContext orders)
    {
        public OrdersSampleDbContext Orders { get; } = orders;
    }

    internal sealed record ShipSampleOrderCommand
        : ICommand;

    internal sealed class ShipSampleOrderCommandHandler
        : ICommandHandler<ShipSampleOrderCommand>
    {
        public Task<Result> Handle(
            ShipSampleOrderCommand request,
            CancellationToken cancellationToken)
            => Task.FromResult(Result.Success());
    }
}
