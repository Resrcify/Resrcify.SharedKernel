using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Resrcify.SharedKernel.MessageBus.Configuration;
using Resrcify.SharedKernel.Sagas.Runtime;
using Resrcify.SharedKernel.UnitOfWork.Abstractions;
using Resrcify.SharedKernel.UnitOfWork.Outbox;

namespace Resrcify.SharedKernel.Sagas.Outbox;

/// <summary>The outbox rows that carry sagas' messages (<see cref="SagaMessagesDue"/>), as the saga storage and <see cref="ISagaSender"/> write them.</summary>
internal static class SagaOutboxRows
{
    /// <summary>The serializer and the bus' JSON options of <paramref name="scope"/>.</summary>
    public static (IOutboxSerializer Serializer, JsonSerializerOptions Json) Writers(IServiceProvider scope)
        => (scope.GetService<IOutboxSerializer>() ?? new SystemTextJsonOutboxSerializer(),
            scope.GetRequiredService<MessageBusSettings>().ResolveJsonOptions(scope));

    /// <summary>
    /// One outbox row sending <paramref name="sends"/> together, due at once or at <paramref name="dueOnUtc"/> when that
    /// is later than <paramref name="now"/>.
    /// </summary>
    public static OutboxMessage Row(
        IOutboxSerializer serializer,
        JsonSerializerOptions json,
        Guid id,
        string saga,
        Guid sagaId,
        IEnumerable<SagaSend> sends,
        DateTime now,
        DateTime? dueOnUtc = null)
    {
        var due = new SagaMessagesDue(id, saga, sagaId, [.. sends.Select(send => ToMessage(send, json))]);
        var later = dueOnUtc > now ? dueOnUtc : null;
        return new OutboxMessage
        {
            Id = due.Id,
            Type = typeof(SagaMessagesDue).FullName!,
            Content = serializer.Serialize(due),
            // A timeout occurs at its due time: it is processed in that order, and waits (in the backlog's age, a
            // failed send included) from then, not from when it was scheduled.
            OccurredOnUtc = later ?? now,
            NextAttemptOnUtc = later,
        };
    }

    private static SagaMessagesDue.Message ToMessage(SagaSend send, JsonSerializerOptions json)
    {
        var type = send.Message.GetType();
        return new SagaMessagesDue.Message(
            send.Delivery,
            // The type and its assembly, without the version: a timeout scheduled by one release still resolves in
            // another (a rollback included).
            $"{type.FullName}, {type.Assembly.GetName().Name}",
            JsonSerializer.Serialize(send.Message, type, json),
            send.Headers,
            type.Name);
    }
}
