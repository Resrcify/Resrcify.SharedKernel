using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Quartz;
using Rebus.Bus;
using Rebus.Transport.InMem;
using Resrcify.SharedKernel.Mediator.Extensions;
using Resrcify.SharedKernel.MessageBus.Extensions;
using Resrcify.SharedKernel.Sagas.Extensions;
using Resrcify.SharedKernel.Sagas.Data;
using Resrcify.SharedKernel.Sagas.IntegrationTests.Models;
using Resrcify.SharedKernel.UnitOfWork.BackgroundJobs;
using Resrcify.SharedKernel.UnitOfWork.Extensions;
using Resrcify.SharedKernel.UnitOfWork.Outbox;
using Resrcify.SharedKernel.UnitOfWork.Postgres.Extensions;

namespace Resrcify.SharedKernel.Sagas.IntegrationTests.Fixtures;

/// <summary>
/// A service as it sets itself up for sagas, on a fresh database: its DbContext with the outbox and the saga tables, the
/// outbox job and lanes (polled only when a test drains them), the bus on an in-memory network with its input queue,
/// a SharedKernel responder for the saga's requests, and the order saga. The clock is fake: a test advances it to make
/// timeouts due.
/// </summary>
internal sealed class SagaTestHost : IAsyncDisposable
{
    /// <summary>How long the outbox job and lanes wait between polls: far longer than a test, so only a drain runs them.</summary>
    private static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(10);

    public static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);

    private SagaTestHost(IHost host, FakeTimeProvider time)
    {
        Host = host;
        Time = time;
    }

    public IHost Host { get; }

    public FakeTimeProvider Time { get; }

    public IServiceProvider Services => Host.Services;

    public static async Task<SagaTestHost> CreateAsync(
        PostgresFixture postgres,
        bool withInputQueue = true,
        bool lockAcrossInstances = false)
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var builder = Microsoft.Extensions.Hosting.Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(postgres.IsolatedDatabaseSettings());
        builder.Services.AddLogging(logging => logging.AddFakeLogging().SetMinimumLevel(LogLevel.Debug));
        builder.Services.AddSingleton<ConflictOnce>();
        builder.Services.AddSingleton<HoldGate>();
        builder.Services.AddSingleton<TimeProvider>(time);
        builder.Services.AddMediator(cfg => cfg.RegisterServicesFromAssemblies(typeof(SagaTestHost).Assembly));
        builder.Services.AddPostgresDbContext<TestDbContext>(builder.Configuration, db => db.WithOutbox());
        builder.Services.AddOutboxLanes<TestDbContext>(lanes => lanes.PollInterval = PollInterval);
        builder.Services.AddOutboxProcessing<TestDbContext>(
            new SystemTextJsonOutboxSerializer(),
            outbox =>
            {
                outbox.ProcessInterval = PollInterval;
                outbox.DelayBeforeStart = PollInterval;
            });
        builder.Services.AddQuartzHostedService();

        var network = new InMemNetwork();
        builder.Services.AddMessageBus(bus =>
        {
            bus.UseInMemory(network);
            if (withInputQueue)
                bus.WithInputQueue("orders");
            bus.AddRequest<AskForStock, StockLevel>()
                .AddRateLimitedQueue<AskForStock, StockLevel, StockResponder>(queue => queue.PerSecond = 100)
                .AddSagas<TestDbContext>(sagas =>
                {
                    sagas
                        .AddSaga<OrderSaga, OrderData, OrderState>("order", stuckAfter: TimeSpan.FromHours(2))
                        .AddSaga<ParcelSaga, Parcel, ParcelState>("parcel")
                        .AddReplyHandler<StockLevel, StockReplyHandler>(OrderSaga.StockKind);
                    if (lockAcrossInstances)
                        sagas.LockAcrossInstances();
                });
        });

        builder.Services.AddHealthChecks().AddSagas<TestDbContext>();

        var host = builder.Build();
        await using (var scope = host.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<TestDbContext>().Database.EnsureCreatedAsync();
        return new SagaTestHost(host, time);
    }

    public Task StartAsync()
        => Host.StartAsync();

    public async ValueTask DisposeAsync()
    {
        await Host.StopAsync();
        await using (var scope = Host.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<TestDbContext>().Database.EnsureDeletedAsync();
        Host.Dispose();
    }

    /// <summary>Sends <paramref name="message"/> to the service's own input queue.</summary>
    public Task SendAsync(object message)
        => Services.GetRequiredService<IBus>().SendLocal(message);

    /// <summary>Processes the outbox until nothing in it is due (the saga's sends, the timeouts that came due).</summary>
    public Task DrainOutboxAsync()
        => Services.GetRequiredService<OutboxWakeUp<TestDbContext>>().DrainAsync(WaitLimit);

    /// <summary>Reads the database until <paramref name="condition"/> holds (real time, at most 20 s).</summary>
    public async Task<T> WaitForAsync<T>(Func<TestDbContext, Task<T>> read, Func<T, bool> condition)
    {
        var started = TimeProvider.System.GetTimestamp();
        while (true)
        {
            var value = await ReadAsync(read);
            if (condition(value))
                return value;
            if (TimeProvider.System.GetElapsedTime(started) > WaitLimit)
                throw new TimeoutException($"The condition didn't hold within {WaitLimit.TotalSeconds} s; last read: {value}.");
            await Task.Delay(TimeSpan.FromMilliseconds(25));
        }
    }

    public async Task<T> ReadAsync<T>(Func<TestDbContext, Task<T>> read)
    {
        await using var scope = Services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<TestDbContext>());
    }

    /// <summary>
    /// The order's saga, once stored: its row in the saga tables, and its data (its own row in <c>Orders</c>, with the state
    /// and finish the saga tables keep) as JSON.
    /// </summary>
    public Task<SagaInstanceView> WaitForSagaAsync(Func<SagaInstanceView, bool> condition)
        => WaitForAsync(
            async context =>
            {
                var stored = await context.Sagas
                    .Join(context.Orders, saga => saga.Id, order => EF.Property<Guid>(order, SagaDataConfiguration.SagaIdProperty), (saga, order) => new { Saga = saga, Order = order })
                    .FirstOrDefaultAsync();
                return stored is null
                    ? SagaInstanceView.None
                    : new SagaInstanceView(
                        stored.Saga.Id,
                        stored.Saga.State,
                        stored.Saga.IsFinished,
                        stored.Saga.Revision,
                        JsonSerializer.Serialize(
                            new
                            {
                                stored.Order.OrderId,
                                stored.Order.Paid,
                                stored.Order.Reserved,
                                stored.Order.Changes,
                                stored.Saga.State,
                                stored.Saga.IsFinished,
                            },
                            ViewJson));
            },
            condition);

    private static readonly JsonSerializerOptions ViewJson = new(JsonSerializerDefaults.Web);
}

/// <summary>What a test reads of a saga's row.</summary>
internal sealed record SagaInstanceView(Guid Id, string State, bool IsFinished, int Revision, string Data)
{
    public static SagaInstanceView None { get; } = new(Guid.Empty, string.Empty, false, -1, string.Empty);
}
