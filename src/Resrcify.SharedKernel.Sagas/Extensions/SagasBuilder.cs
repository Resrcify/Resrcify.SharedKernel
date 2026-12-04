using System;
using System.Linq;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Rebus.Handlers;
using Resrcify.SharedKernel.Abstractions.Sagas;
using Resrcify.SharedKernel.MessageBus.Configuration;
using Resrcify.SharedKernel.MessageBus.ScatterGather;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Sagas.Data;
using Resrcify.SharedKernel.Sagas.Diagnostics;
using Resrcify.SharedKernel.Sagas.Requests;
using Resrcify.SharedKernel.Sagas.Runtime;

namespace Resrcify.SharedKernel.Sagas.Extensions;

/// <summary>The service's sagas and their reply handlers, stored in <typeparamref name="TDbContext"/> (<c>AddSagas</c>).</summary>
public sealed class SagasBuilder<TDbContext>
    where TDbContext : DbContext
{
    private readonly MessageBusBuilder _bus;
    private bool _failedRepliesHandled;

    internal SagasBuilder(MessageBusBuilder bus)
        => _bus = bus;

    internal SagaTypeRegistry Registry { get; } = new();

    internal SagaReplyKinds ReplyKinds { get; } = new();

    internal SagaOptions Options { get; } = new();

    /// <summary>Whether a saga's messages are taken one at a time across instances too (<see cref="LockAcrossInstances"/>).</summary>
    internal bool LocksAcrossInstances { get; private set; }

    private IServiceCollection Services => _bus.Services;

    /// <summary>
    /// Registers <typeparamref name="TSaga"/>: a Rebus saga handler for every message type its state machine names,
    /// on the service's input queue. <typeparamref name="TSaga"/> is resolved from each message's DI scope. In an app
    /// hosting modules, a saga no listed module owns is not registered (a module that isn't listed handles nothing), and
    /// a saga whose module has its own database (<c>AddModuleDatabase</c>) is stored there: <typeparamref name="TDbContext"/>
    /// must be that module's context, or this throws.
    /// </summary>
    /// <param name="name">The name its rows, logs and metrics carry; its class name when <see langword="null"/>. Keep it once stored.</param>
    /// <param name="stuckAfter">Its own <see cref="SagaOptions.StuckAfter"/>.</param>
    public SagasBuilder<TDbContext> AddSaga<TSaga, TData, TState>(
        string? name = null,
        TimeSpan? stuckAfter = null)
        where TSaga : StateMachineSaga<TData, TState>
        where TData : class, ISagaData<TState>
        where TState : struct, Enum
    {
        if (stuckAfter is { } quiet && quiet <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(stuckAfter), stuckAfter, "A saga's StuckAfter must be positive.");
        var sagaName = name ?? typeof(TSaga).Name;
        if (!ModuleSagas.IsHosted<TSaga, TDbContext>(Services))
            return this;

        // Declarations only (StateMachineSaga.Define): the message types, without the saga's dependencies.
        var definition = ((TSaga)RuntimeHelpers.GetUninitializedObject(typeof(TSaga))).Describe();
        Registry.Add(new SagaTypeInfo(
            sagaName,
            typeof(TSaga),
            typeof(TData),
            typeof(TState),
            stuckAfter,
            [.. definition.CorrelatedProperties]));
        var initiating = definition.InitiatingTypes;
        foreach (var messageType in definition.MessageTypes)
        {
            Registry.AddMessage(sagaName, messageType);
            var handler = initiating.Contains(messageType)
                ? typeof(InitiatingSagaMessageHandler<,,,>)
                : typeof(SagaMessageHandler<,,,>);
            Services.AddTransient(
                typeof(IHandleMessages<>).MakeGenericType(messageType),
                handler.MakeGenericType(typeof(TSaga), typeof(TData), typeof(TState), messageType));
            _bus.Settings.Receive(messageType);
        }
        Services.TryAddScoped<TSaga>();
        return this;
    }

    /// <summary>
    /// Registers <typeparamref name="THandler"/> for the replies to sagas' requests answered with a
    /// <typeparamref name="TResponse"/>, and for the failures of requests of <paramref name="kind"/> (the kind the saga
    /// passes to <c>Request</c>). Add the request itself with the bus' <c>AddRequest</c>.
    /// </summary>
    public SagasBuilder<TDbContext> AddReplyHandler<TResponse, THandler>(string kind)
        where TResponse : class
        where THandler : class, ISagaReplyHandler<TResponse>
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        ReplyKinds.Add(kind, typeof(TResponse), (provider, address, errors, cancellationToken) => SagaReplies.HandleAsync(
            provider.GetRequiredService<TDbContext>(),
            provider.GetRequiredService<ISagaReplyHandler<TResponse>>(),
            address,
            Result.Failure<TResponse>(errors),
            cancellationToken));
        Services.TryAddScoped<ISagaReplyHandler<TResponse>, THandler>();
        Services.TryAddEnumerable(ServiceDescriptor.Transient<IHandleMessages<TResponse>, SagaReplyMessageHandler<TDbContext, TResponse>>());
        _bus.Settings.Receive(typeof(TResponse));
        if (!_failedRepliesHandled)
        {
            Services.AddTransient<IHandleMessages<ScatterRequestFailed>, SagaFailedReplyMessageHandler>();
            _failedRepliesHandled = true;
        }
        return this;
    }

    /// <summary>
    /// A saga handles one message at a time across every instance of the service, not only within one: each message
    /// takes its saga's lock in the database too (a PostgreSQL session advisory lock, on a connection of its own while it
    /// is handled), so two instances' messages of one saga wait for each other instead of meeting on the saga's revision.
    /// PostgreSQL only. Without it the lock is per instance, and two instances' messages of a saga meet the revision check
    /// (one is tried again).
    /// </summary>
    public SagasBuilder<TDbContext> LockAcrossInstances()
    {
        LocksAcrossInstances = true;
        return this;
    }

    /// <summary>The monitor's and the retention's settings (defaults: <see cref="SagaOptions"/>).</summary>
    public SagasBuilder<TDbContext> Configure(Action<SagaOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(Options);
        Options.Validate();
        return this;
    }
}
