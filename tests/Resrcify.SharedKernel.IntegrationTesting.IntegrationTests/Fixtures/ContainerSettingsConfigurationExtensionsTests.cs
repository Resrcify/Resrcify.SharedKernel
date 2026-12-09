using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Resrcify.SharedKernel.IntegrationTesting.Fixtures;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.IntegrationTesting.IntegrationTests.Fixtures;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit requires public test classes for discovery.")]
public sealed class ContainerSettingsConfigurationExtensionsTests(
    PostgresContainerFixture postgres)
    : IClassFixture<PostgresContainerFixture>
{
    [Fact]
    public async Task AddIsolatedDatabaseAsync_ShouldPointTheHostAtTheDatabaseItMade()
    {
        await using var host = await IsolatedDatabaseHost.StartAsync(postgres);
        var configuration = host.Services.GetRequiredService<IConfiguration>();

        configuration["Database:Database"].ShouldBe(host.Database.Name);
        configuration["Database:Database"].ShouldStartWith("test_");
        configuration["Database:Host"].ShouldBe(postgres.Host);
        configuration["Database:Port"].ShouldBe(postgres.Port);
        configuration["Migrations:Run"].ShouldBe("false");
    }

    [Fact]
    public async Task AddIsolatedDatabaseAsync_ShouldNameAFreshDatabaseEachTime()
    {
        await using var first = await IsolatedDatabaseHost.StartAsync(postgres);
        await using var second = await IsolatedDatabaseHost.StartAsync(postgres);

        second.Database.Name.ShouldNotBe(first.Database.Name);
    }

    [Fact]
    public async Task AHostOwningItsDatabase_ShouldDisposeIt()
    {
        var host = await IsolatedDatabaseHost.StartAsync(postgres);
        var database = host.Database;

        await host.DisposeAsync();

        database.IsDisposed.ShouldBeTrue();
    }

    /// <summary>
    /// A database a test makes for one host: what such a type holds (a service provider, a connection) is
    /// disposable, so the database is.
    /// </summary>
    private sealed class IsolatedTestDatabase : IAsyncDisposable
    {
        private IsolatedTestDatabase(string name) => Name = name;

        public string Name { get; }

        public bool IsDisposed { get; private set; }

        public static Task<IsolatedTestDatabase> CreateAsync(PostgresContainerFixture postgres, string name)
        {
            ArgumentNullException.ThrowIfNull(postgres);
            return Task.FromResult(new IsolatedTestDatabase(name));
        }

        public ValueTask DisposeAsync()
        {
            IsDisposed = true;
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// An in-process host over its own database, built as an app's endpoint tests build theirs (under
    /// warnings-as-errors and every analyzer rule): the host owns the database and disposes it with the app.
    /// </summary>
    private sealed class IsolatedDatabaseHost(WebApplication app, IsolatedTestDatabase database) : IAsyncDisposable
    {
        public IServiceProvider Services => app.Services;

        public IsolatedTestDatabase Database { get; } = database;

        public static async Task<IsolatedDatabaseHost> StartAsync(PostgresContainerFixture postgres)
        {
            ArgumentNullException.ThrowIfNull(postgres);
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Logging.ClearProviders();
            var database = await builder.Configuration.AddIsolatedDatabaseAsync(
                postgres,
                name => IsolatedTestDatabase.CreateAsync(postgres, name));
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Migrations:Run"] = "false",
            });
            builder.Services.AddRouting();

            var app = builder.Build();
            await app.StartAsync();
            return new IsolatedDatabaseHost(app, database);
        }

        public async ValueTask DisposeAsync()
        {
            await app.DisposeAsync();
            await Database.DisposeAsync();
        }
    }
}
