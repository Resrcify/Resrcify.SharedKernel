using System.Threading;
using System.Threading.Tasks;
using Resrcify.SharedKernel.Abstractions.MessageBus;
using Resrcify.SharedKernel.Results.Primitives;

namespace Resrcify.SharedKernel.MessageBus.UnitTests.Modules.Ledger;

/// <summary>An event two test modules consume.</summary>
internal sealed record AccountOpened(string Id);

/// <summary>The Ledger test module's consumer.</summary>
internal sealed class LedgerAccountOpenedHandler
    : IIntegrationEventHandler<AccountOpened>
{
    public Task<Result> HandleAsync(
        AccountOpened integrationEvent,
        CancellationToken cancellationToken)
        => Task.FromResult(Result.Success());
}
