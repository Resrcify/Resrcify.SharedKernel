using System.Threading;
using System.Threading.Tasks;
using FluentValidation;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Results.Primitives;

namespace Resrcify.SharedKernel.Mediator.UnitTests.Modules.Shipping;

/// <summary>A command of a module the test apps don't list.</summary>
internal sealed record ShipOrder
    : ICommand;

internal sealed class ShipOrderHandler
    : ICommandHandler<ShipOrder>
{
    public Task<Result> Handle(
        ShipOrder request,
        CancellationToken cancellationToken)
        => Task.FromResult(Result.Success());
}

internal sealed class ShipOrderValidator
    : AbstractValidator<ShipOrder>;

internal sealed class RouteShipmentStep
    : IFeatureStep
{
    private readonly string _direction = "north";

    public string Route()
        => _direction;
}
