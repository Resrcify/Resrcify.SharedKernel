using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Resrcify.SharedKernel.Abstractions.MessageBus;
using Resrcify.SharedKernel.Results.Primitives;

namespace Resrcify.SharedKernel.MessageBus.UnitTests.Modules.Ledger;

/// <summary>An event two test modules consume.</summary>
internal sealed record AccountOpened(string Id);

/// <summary>The Ledger test module's consumer: it logs <see cref="Message"/> for each event.</summary>
internal sealed class LedgerAccountOpenedHandler(ILogger<LedgerAccountOpenedHandler> logger)
    : IIntegrationEventHandler<AccountOpened>
{
    public const string Message = "ledger opened an account";

    public Task<Result> HandleAsync(
        AccountOpened integrationEvent,
        CancellationToken cancellationToken)
    {
        if (logger.IsEnabled(LogLevel.Information))
            logger.LogInformation(Message);
        return Task.FromResult(Result.Success());
    }
}
