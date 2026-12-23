using System.Threading;
using System.Threading.Tasks;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Mediator.UnitTests.Recorders;
using Resrcify.SharedKernel.Results.Primitives;

namespace Resrcify.SharedKernel.Mediator.UnitTests.Modules.Billing;

/// <summary>A command of the Billing test module.</summary>
internal sealed record ChargeCard
    : ICommand;

internal sealed class ChargeCardHandler(CallLog log)
    : ICommandHandler<ChargeCard>
{
    public Task<Result> Handle(
        ChargeCard request,
        CancellationToken cancellationToken)
    {
        log.Add($"handle {nameof(ChargeCard)}");
        return Task.FromResult(Result.Success());
    }
}
