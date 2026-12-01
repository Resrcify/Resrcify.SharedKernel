using System;
using System.Threading.Tasks;
using Rebus.Messages;
using Rebus.Retry;
using Rebus.Transport;
using Resrcify.SharedKernel.MessageBus.ErrorQueues;

namespace Resrcify.SharedKernel.MessageBus.Diagnostics;

/// <summary>
/// Stamps when each message that kept failing goes to the error queue (<c>resrcify-dead-lettered-on</c>, which the
/// error queue's redelivery measures its first wait from), counts it (<c>messagebus.messages.dead_lettered</c>), and lets
/// Rebus' error handler move it to the error queue as usual.
/// </summary>
internal sealed class DeadLetterCountingErrorHandler(
    IErrorHandler inner,
    string queueName,
    TimeProvider time)
    : IErrorHandler
{
    public async Task HandlePoisonMessage(TransportMessage transportMessage, ITransactionContext transactionContext, ExceptionInfo exception)
    {
        ArgumentNullException.ThrowIfNull(transportMessage);
        transportMessage.Headers.TryGetValue(Headers.Type, out var messageType);
        transportMessage.Headers[StoredMessageHeaders.DeadLetteredOn] = StoredMessageHeaders.FormatTime(time.GetUtcNow());
        await inner.HandlePoisonMessage(transportMessage, transactionContext, exception);
        MessageBusDiagnostics.RecordDeadLettered(queueName, messageType ?? "unknown");
    }
}
