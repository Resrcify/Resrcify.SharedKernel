using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Rebus.Bus;
using Rebus.Messages;
using Rebus.Transport;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Abstractions.MessageBus;
using Resrcify.SharedKernel.Abstractions.UnitOfWork;
using Resrcify.SharedKernel.MessageBus.Configuration;
using Resrcify.SharedKernel.Sagas.Runtime;

namespace Resrcify.SharedKernel.Sagas.Outbox;

/// <summary>
/// Sends a saga's messages (<see cref="SagaMessagesDue"/>) when the outbox processes them: all in one Rebus
/// transaction, so they go out together or not at all, each with an id that stays the same when the outbox message is
/// tried again (a receiver can recognise a repeat: delivery is at least once).
/// </summary>
internal sealed class SagaMessagesDueHandler(
    IBus bus,
    IEventBus eventBus,
    MessageBusSettings settings,
    IServiceProvider provider,
    IOutboxMessageContext outboxMessage)
    : INotificationHandler<SagaMessagesDue>
{
    private static readonly ConcurrentDictionary<string, Type> Types = new(StringComparer.Ordinal);

    public async Task Handle(SagaMessagesDue notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        var json = settings.ResolveJsonOptions(provider);
        using var sending = new RebusTransactionScope();
        foreach (var message in notification.Messages)
            await SendAsync(message, json, cancellationToken);
        await sending.CompleteAsync();
    }

    private async Task SendAsync(
        SagaMessagesDue.Message message,
        JsonSerializerOptions json,
        CancellationToken cancellationToken)
    {
        var type = TypeOf(message);
        var body = JsonSerializer.Deserialize(message.Body, type, json)
            ?? throw new InvalidOperationException($"A saga's {type.Name} was stored as null.");

        if (message.Delivery == SagaDelivery.Publish)
        {
            await eventBus.PublishAsync(body, cancellationToken);
            return;
        }

        var headers = new Dictionary<string, string>(message.Headers, StringComparer.Ordinal);
        if (outboxMessage.NextStableId($"saga-{message.Delivery}:{settings.WireNameOf(type)}") is { } stableId)
            headers[Headers.MessageId] = stableId.ToString("D");
        if (message.Delivery == SagaDelivery.SendLocal)
            await bus.SendLocal(body, headers);
        else
            await bus.Send(body, headers);
    }

    // By its full name and assembly; else (a release moved it) by its class name, among the loaded types.
    private static Type TypeOf(SagaMessagesDue.Message message)
        => Types.GetOrAdd(
            message.Type,
            static (typeName, name) => Type.GetType(typeName, throwOnError: false)
                ?? (name is null ? null : ByClassName(name))
                ?? throw new InvalidOperationException(
                    $"A saga sent {typeName}, which no longer resolves to a type, by its name or by its class name ({name})."),
            message.Name);

    private static Type? ByClassName(string name)
    {
        var found = AppDomain.CurrentDomain.GetAssemblies()
            .Where(assembly => !assembly.IsDynamic)
            .SelectMany(LoadableTypes)
            .Where(type => type.Name == name && !type.IsGenericTypeDefinition)
            .ToList();
        return found.Count switch
        {
            1 => found[0],
            0 => null,
            _ => throw new InvalidOperationException(
                $"A saga sent a {name}, and more than one type has that class name ({string.Join(", ", found.Select(type => type.FullName))})."),
        };
    }

    private static Type[] LoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            return [.. exception.Types.OfType<Type>()];
        }
    }
}
