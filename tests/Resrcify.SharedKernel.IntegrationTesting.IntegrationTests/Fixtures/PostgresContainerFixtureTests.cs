using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Threading.Tasks;
using Npgsql;
using Resrcify.SharedKernel.IntegrationTesting.Fixtures;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.IntegrationTesting.IntegrationTests.Fixtures;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit requires public test classes for discovery.")]
public sealed class PostgresContainerFixtureTests(
    PostgresContainerFixture postgres)
    : IClassFixture<PostgresContainerFixture>
{
    [Fact]
    public async Task DatabaseSettings_ShouldReachTheContainersDatabase()
    {
        var settings = postgres.DatabaseSettings();
        var connection = new NpgsqlConnectionStringBuilder
        {
            Host = settings["Database:Host"],
            Port = int.Parse(settings["Database:Port"]!, CultureInfo.InvariantCulture),
            Database = settings["Database:Database"],
            Username = settings["Database:Username"],
            Password = settings["Database:Password"],
        };

        await using var database = new NpgsqlConnection(connection.ConnectionString);
        await database.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand("SELECT current_database()", database);

        (await command.ExecuteScalarAsync(
            TestContext.Current.CancellationToken)).ShouldBe(new NpgsqlConnectionStringBuilder(postgres.Container.GetConnectionString()).Database);
    }

    [Fact]
    public void DatabaseSettings_ShouldNameTheDatabaseAskedFor()
        => postgres.DatabaseSettings("OtherDb")["Database:Database"].ShouldBe("OtherDb");

    [Fact]
    public void CreateIsolatedDatabaseSettings_ShouldNameAFreshDatabaseEachTime()
    {
        var first = postgres.CreateIsolatedDatabaseSettings();
        var second = postgres.CreateIsolatedDatabaseSettings();

        first["Database:Database"].ShouldStartWith("test_");
        second["Database:Database"].ShouldNotBe(first["Database:Database"]);
        second["Database:Host"].ShouldBe(first["Database:Host"]);
    }
}
