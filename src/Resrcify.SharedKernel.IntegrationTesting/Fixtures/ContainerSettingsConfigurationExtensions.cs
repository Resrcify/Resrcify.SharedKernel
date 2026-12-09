using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;

namespace Resrcify.SharedKernel.IntegrationTesting.Fixtures;

/// <summary>
/// Writes a container's settings into the configuration of a host a test builds itself, as <c>ServiceHostFixture</c>
/// writes them into its own.
/// </summary>
public static class ContainerSettingsConfigurationExtensions
{
    /// <summary>
    /// Names a fresh database on the container, has <paramref name="create"/> make the test's own database under that
    /// name, then writes the <c>Database:*</c> settings naming it (<see cref="PostgresContainerFixture.CreateIsolatedDatabaseSettings"/>).
    /// </summary>
    /// <remarks>
    /// The host never reads the name back off its database to configure itself, so a disposable database handed to the
    /// host passes CA2000: passing <c>database.Name</c> on to <see cref="PostgresContainerFixture.DatabaseSettings"/>
    /// makes the analyzer report the database as never disposed, though the host owns it.
    /// </remarks>
    /// <typeparam name="TDatabase">The test's database type, usually disposable.</typeparam>
    /// <param name="configuration">The host's configuration.</param>
    /// <param name="postgres">The container the database lives on.</param>
    /// <param name="create">Makes the database under the name it is given.</param>
    /// <returns>The database <paramref name="create"/> made.</returns>
    public static async Task<TDatabase> AddIsolatedDatabaseAsync<TDatabase>(
        this IConfigurationBuilder configuration,
        PostgresContainerFixture postgres,
        Func<string, Task<TDatabase>> create)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(postgres);
        ArgumentNullException.ThrowIfNull(create);

        var settings = postgres.CreateIsolatedDatabaseSettings();
        var database = await create(settings["Database:Database"]!);
        configuration.AddInMemoryCollection(settings);
        return database;
    }
}
