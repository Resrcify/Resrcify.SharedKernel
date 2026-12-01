using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;
using Resrcify.SharedKernel.Sagas.Runtime;

namespace Resrcify.SharedKernel.Sagas.Outbox;

/// <summary>
/// <see cref="ISagaSender"/> on <typeparamref name="TDbContext"/>: each message an outbox row of its own (a
/// <see cref="SagaMessagesDue"/> of no saga), added to the scope's context for the caller's save.
/// </summary>
internal sealed class SagaOutboxSender<TDbContext>(
    TDbContext context,
    IServiceProvider scope,
    TimeProvider time)
    : ISagaSender
    where TDbContext : DbContext
{
    /// <summary>The saga name a message sent from outside a saga carries in its outbox row.</summary>
    internal const string Outside = "(outside a saga)";

    public void SendLocal(object message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var (serializer, json) = SagaOutboxRows.Writers(scope);
        var send = new SagaSend(SagaDelivery.SendLocal, message, new Dictionary<string, string>(StringComparer.Ordinal));
        context.Add(SagaOutboxRows.Row(
            serializer,
            json,
            Guid.NewGuid(),
            Outside,
            Guid.Empty,
            [send],
            time.GetUtcNow().UtcDateTime));
    }
}
