using System;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using FluentValidation;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Mediator.UnitTests.Recorders;
using Resrcify.SharedKernel.Results.Primitives;

namespace Resrcify.SharedKernel.Mediator.UnitTests.Modules.Orders;

/// <summary>A command of the Orders test module.</summary>
internal sealed record PlaceOrder(string Item)
    : ICommand;

internal sealed class PlaceOrderHandler(CallLog log)
    : ICommandHandler<PlaceOrder>
{
    public Task<Result> Handle(
        PlaceOrder request,
        CancellationToken cancellationToken)
    {
        log.Add($"handle {nameof(PlaceOrder)}");
        return Task.FromResult(Result.Success());
    }
}

internal sealed class PlaceOrderValidator
    : AbstractValidator<PlaceOrder>
{
    public PlaceOrderValidator()
        => RuleFor(order => order.Item).NotEmpty();
}

internal sealed class PriceOrderStep
    : IFeatureStep
{
    private readonly decimal _perLetter = 1m;

    public decimal Price(string item)
        => item.Length * _perLetter;
}

/// <summary>A transactional command of the Orders module, without a handler: the tests resolve its behavior alone.</summary>
internal sealed record ArchiveOrders
    : ITransactionCommand
{
    public TimeSpan? CommandTimeout => null;

    public IsolationLevel? IsolationLevel => null;
}
