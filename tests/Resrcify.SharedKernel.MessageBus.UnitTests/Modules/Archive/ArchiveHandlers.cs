using System.Threading;
using System.Threading.Tasks;
using Resrcify.SharedKernel.Abstractions.MessageBus;
using Resrcify.SharedKernel.MessageBus.UnitTests.Modules.Ledger;
using Resrcify.SharedKernel.Results.Primitives;

namespace Resrcify.SharedKernel.MessageBus.UnitTests.Modules.Archive;

/// <summary>An event only the Archive test module consumes.</summary>
internal sealed record AccountClosed(string Id);

/// <summary>The Archive test module's consumers.</summary>
internal sealed class ArchiveAccountOpenedHandler
    : IIntegrationEventHandler<AccountOpened>
{
    public Task<Result> HandleAsync(
        AccountOpened integrationEvent,
        CancellationToken cancellationToken)
        => Task.FromResult(Result.Success());
}

internal sealed class ArchiveAccountClosedHandler
    : IIntegrationEventHandler<AccountClosed>
{
    public Task<Result> HandleAsync(
        AccountClosed integrationEvent,
        CancellationToken cancellationToken)
        => Task.FromResult(Result.Success());
}
