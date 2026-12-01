using System;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Rebus.Sagas;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Abstractions.Sagas;
using Resrcify.SharedKernel.Abstractions.UnitOfWork;
using Resrcify.SharedKernel.MessageBus.Configuration;
using Resrcify.SharedKernel.Sagas.Administration;
using Resrcify.SharedKernel.Sagas.Diagnostics;
using Resrcify.SharedKernel.Sagas.Outbox;
using Resrcify.SharedKernel.Sagas.Runtime;
using Resrcify.SharedKernel.Sagas.Storage;
using Resrcify.SharedKernel.UnitOfWork.Outbox;

namespace Resrcify.SharedKernel.Sagas.Extensions;

/// <summary>Sagas on the service's message bus.</summary>
public static class SagaMessageBusBuilderExtensions
{
    /// <summary>
    /// Runs the service's sagas on its input queue (<c>WithInputQueue</c>, required), stored in
    /// <typeparamref name="TDbContext"/> (map the tables with <c>ApplySagaConfiguration</c>). Their sends and timeouts go
    /// through <typeparamref name="TDbContext"/>'s outbox (<c>AddOutboxProcessing</c>, required), in its
    /// <see cref="SagaMessagesDue.LaneName"/> lane. The start fails when a state machine doesn't validate
    /// (<c>SagaDefinition.Validate</c>) or the bus has no input queue.
    /// </summary>
    /// <example>
    /// <code>
    /// services.AddMessageBus(bus => bus
    ///     .UseRabbitMqFromConfiguration()
    ///     .WithInputQueue("tournamentmanagement")
    ///     .AddRequest&lt;LeaderboardRequest, LeaderboardResponse&gt;()
    ///     .AddSagas&lt;TournamentDbContext&gt;(sagas => sagas
    ///         .AddSaga&lt;EventSyncSaga, EventSync, EventSyncState&gt;()
    ///         .AddReplyHandler&lt;LeaderboardResponse, RosterReplyHandler&gt;("roster")));
    /// </code>
    /// </example>
    public static MessageBusBuilder AddSagas<TDbContext>(
        this MessageBusBuilder bus,
        Action<SagasBuilder<TDbContext>> configure)
        where TDbContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(configure);
        if (bus.Services.Any(descriptor => descriptor.ServiceType == typeof(SagaTypeRegistry)))
            throw new InvalidOperationException(
                "AddSagas is called once per bus: register every saga and reply handler in that one call (one DbContext).");
        var sagas = new SagasBuilder<TDbContext>(bus);
        configure(sagas);

        var services = bus.Services;
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(sagas.Registry);
        services.AddSingleton(sagas.ReplyKinds);
        services.AddSingleton(sagas.Options);
        services.TryAddScoped<ISagaRequestStore, EfSagaRequestStore<TDbContext>>();
        services.TryAddScoped<SagaRuntime>();
        services.TryAddScoped<ISagaSender, SagaOutboxSender<TDbContext>>();

        // The saga storage of the service's own bus (Rebus' ISagaStorage), on the message's DbContext: one message at a
        // time per saga (SagaInstanceLocks), so a saga's messages arriving together wait for each other instead of
        // failing on its revision.
        var registry = sagas.Registry;
        var locks = new SagaInstanceLocks();
        services.AddSingleton(locks);
        // Across instances too, when asked (LockAcrossInstances: PostgreSQL advisory locks).
        var databaseLocks = sagas.LocksAcrossInstances ? new SagaDatabaseLocks() : null;
        bus.Settings.ConfigureInputBus((options, _) => options.Register<ISagaStorage>(_ => new EfSagaStorage<TDbContext>(registry, locks, databaseLocks)));

        // The sends and timeouts, through the outbox's sagas lane.
        services.TryAddEnumerable(ServiceDescriptor.Transient<INotificationHandler<SagaMessagesDue>, SagaMessagesDueHandler>());
        services.AddSingleton<IOutboxLaneEvent>(new SagaLaneEvent());

        services.AddSingleton<SagaMonitor<TDbContext>>();
        services.AddSingleton<IHostedService>(provider => provider.GetRequiredService<SagaMonitor<TDbContext>>());
        services.AddSingleton<IHostedService>(provider => new SagaStartupCheck(
            provider,
            bus.Settings,
            registry));
        services.AddSingleton<IHostedService>(provider => new SagaStoredStatesCheck<TDbContext>(provider, registry));

        // Looking into the sagas and stopping one, for a service's admin endpoints.
        services.TryAddScoped<ISagaAdministration, SagaAdministration<TDbContext>>();
        return bus;
    }
}
