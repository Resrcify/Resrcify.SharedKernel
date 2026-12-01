using System;
using Resrcify.SharedKernel.MessageBus.Configuration;

namespace Resrcify.SharedKernel.MessageBus.ErrorQueues;

/// <summary>Where the service's error queue lives: the in-memory network when it runs on one, otherwise RabbitMQ.</summary>
internal static class ErrorQueueStores
{
    /// <summary>
    /// The store of the service's transport. Ask each time it is used: the test harness moves the service to the
    /// in-memory network after it is registered.
    /// </summary>
    public static IErrorQueueStore For(
        MessageBusSettings settings,
        IServiceProvider provider)
        => settings.InMemoryNetwork is { } network
            ? new InMemoryErrorQueueStore(network)
            : new RabbitMqErrorQueueStore(settings, provider);
}
