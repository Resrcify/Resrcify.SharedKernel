using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Quartz;
using Rebus.Bus;
using Rebus.Transport.InMem;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Mediator.Behaviors;
using Resrcify.SharedKernel.Mediator.Extensions;
using Resrcify.SharedKernel.MessageBus.Extensions;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Sagas.Extensions;
using Resrcify.SharedKernel.Sagas.IntegrationTests.Fixtures;
using Resrcify.SharedKernel.Sagas.IntegrationTests.Modules.Billing;
using Resrcify.SharedKernel.Sagas.IntegrationTests.Modules.Orders;
using Resrcify.SharedKernel.Sagas.IntegrationTests.Modules.Shipping;
using Resrcify.SharedKernel.UnitOfWork.BackgroundJobs;
using Resrcify.SharedKernel.UnitOfWork.Outbox;
using Resrcify.SharedKernel.UnitOfWork.Postgres.Extensions;
using Resrcify.SharedKernel.Web.Modules;

namespace Resrcify.SharedKernel.Sagas.IntegrationTests.Modules;

/// <summary>
/// An app of two modules, Orders and Billing, each with its own database in its own schema of one PostgreSQL database,
/// set up as a host does: <c>AddModules</c> (each module's database through <c>AddModuleDatabase</c>), the one mediator
/// over the modules' types, the bus on an in-memory network consuming the modules' integration events, and the sagas,
/// the Shipping module's among them though the app doesn't list it. The outboxes are polled only when a test drains them.
/// </summary>
internal sealed class ModuleTestHost : IAsyncDisposable
{
    public static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);

    private static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(10);

    private ModuleTestHost(
        IHost host,
        IServiceCollection registrations)
    {
        Host = host;
        Registrations = registrations;
    }

    public IHost Host { get; }

    /// <summary>The app's registrations, as the modules and the host made them.</summary>
    public IServiceCollection Registrations { get; }

    public IServiceProvider Services => Host.Services;

    /// <summary>A module's outbox, polled only when a test drains it.</summary>
    public static void PollRarely(OutboxOptions outbox)
    {
        ArgumentNullException.ThrowIfNull(outbox);
        outbox.ProcessInterval = PollInterval;
        outbox.DelayBeforeStart = PollInterval;
    }

    public static async Task<ModuleTestHost> StartAsync(PostgresFixture postgres)
    {
        var builder = Microsoft.Extensions.Hosting.Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(postgres.IsolatedDatabaseSettings());
        builder.Services.AddLogging();

        var modules = builder.AddModules(new OrdersModule(), new BillingModule());
        builder.Services.AddMediator(cfg => cfg
            .RegisterServicesFromAssemblies(modules.Owns, typeof(ModuleTestHost).Assembly)
            .AddOpenBehavior(typeof(UnitOfWorkPipelineBehavior<,>)));
        builder.Services.AddQuartzHostedService();
        builder.Services.AddMessageBus(bus => bus
            .UseInMemory(new InMemNetwork())
            .WithInputQueue("shop")
            .AddEventHandlers()
            .AddSagas<OrdersDbContext>(sagas => sagas
                .AddSaga<FulfilmentSaga, Fulfilment, FulfilmentState>("fulfilment")
                .AddSaga<ShippingSaga, ShipmentProgress, ShippingState>("shipping")));

        var host = builder.Build();
        await CreateTablesAsync(host.Services);
        await host.StartAsync();
        return new ModuleTestHost(host, builder.Services);
    }

    public async ValueTask DisposeAsync()
    {
        await Host.StopAsync();
        await using (var scope = Host.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<OrdersDbContext>().Database.EnsureDeletedAsync();
        Host.Dispose();
    }

    public async Task SendAsync(IRequest<Result> command)
    {
        await using var scope = Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<ISender>().Send(command);
        if (result.IsFailure)
            throw new InvalidOperationException($"{command.GetType().Name} failed.");
    }

    /// <summary>Sends <paramref name="message"/> to the app's own input queue.</summary>
    public Task SendLocalAsync(object message)
        => Services.GetRequiredService<IBus>().SendLocal(message);

    /// <summary>Processes the Orders module's outbox until nothing in it is due.</summary>
    public Task DrainOrdersOutboxAsync()
        => Services.GetRequiredService<OutboxWakeUp<OrdersDbContext>>().DrainAsync(WaitLimit);

    /// <summary>Reads from a module's database, in a scope of its own.</summary>
    public async Task<T> ReadAsync<TContext, T>(Func<TContext, Task<T>> read)
        where TContext : DbContext
    {
        await using var scope = Services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<TContext>());
    }

    /// <summary>The tables of the database the modules share, as <c>schema.table</c>.</summary>
    public async Task<List<string>> TablesAsync()
    {
        await using var connection = new NpgsqlConnection(Services.GetPostgresConnectionString<OrdersDbContext>());
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT table_schema || '.' || table_name FROM information_schema.tables "
            + "WHERE table_type = 'BASE TABLE' AND table_schema NOT IN ('pg_catalog', 'information_schema') ORDER BY 1",
            connection);
        await using var reader = await command.ExecuteReaderAsync();
        var tables = new List<string>();
        while (await reader.ReadAsync())
            tables.Add(reader.GetString(0));
        return tables;
    }

    /// <summary>Reads until <paramref name="read"/> gives at least <paramref name="expected"/> (real time, at most 20 s).</summary>
    public async Task<int> WaitForCountAsync<TContext>(
        Func<TContext, Task<int>> read,
        int expected)
        where TContext : DbContext
    {
        var started = TimeProvider.System.GetTimestamp();
        while (true)
        {
            var count = await ReadAsync(read);
            if (count >= expected)
                return count;
            if (TimeProvider.System.GetElapsedTime(started) > WaitLimit)
                throw new TimeoutException($"Read {count} within {WaitLimit.TotalSeconds} s, not {expected}.");
            await Task.Delay(TimeSpan.FromMilliseconds(25));
        }
    }

    // Both modules' tables in the one database, each in its schema: the first creates the database with its tables, the
    // second adds its own (the tests have no migrations).
    private static async Task CreateTablesAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<OrdersDbContext>().Database.EnsureCreatedAsync();
        await scope.ServiceProvider
            .GetRequiredService<BillingDbContext>()
            .GetService<IRelationalDatabaseCreator>()
            .CreateTablesAsync();
    }
}
