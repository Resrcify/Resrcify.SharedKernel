using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Resrcify.SharedKernel.UnitOfWork.Outbox;
using Resrcify.SharedKernel.UnitOfWork.Postgres.Configuration;
using Resrcify.SharedKernel.UnitOfWork.Postgres.Extensions;
using Resrcify.SharedKernel.UnitOfWork.Postgres.UnitTests.Modules.Orders;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.UnitOfWork.Postgres.UnitTests.Configuration;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class PostgresDbContextBuilderDefaultSchemaTests
{
    [Fact]
    public async Task WithDefaultSchema_PutsTheContextsTables_TheOutboxIncluded_InTheSchema()
    {
        await using var provider = Build<OrdersDbContext>(db => db.WithDefaultSchema("orders"));
        await using var scope = provider.CreateAsyncScope();
        var model = scope.ServiceProvider.GetRequiredService<OrdersDbContext>().Model;

        model.GetDefaultSchema().ShouldBe("orders");
        model.FindEntityType(typeof(PlacedOrder))!.GetSchema().ShouldBe("orders");
        model.FindEntityType(typeof(OutboxMessage))!.GetSchema().ShouldBe("orders");
    }

    [Fact]
    public async Task WithDefaultSchema_PutsTheMigrationsHistoryTable_InTheSchema()
    {
        await using var provider = Build<OrdersDbContext>(db => db.WithDefaultSchema("orders"));
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();

        var relational = RelationalOptionsExtension.Extract(context.GetService<IDbContextOptions>());

        relational.MigrationsHistoryTableSchema.ShouldBe("orders");
    }

    [Fact]
    public async Task WithDefaultSchema_LeavesTheContextsOwnDefaultSchema()
    {
        await using var provider = Build<OwnSchemaDbContext>(db => db.WithDefaultSchema("orders"));
        await using var scope = provider.CreateAsyncScope();

        scope.ServiceProvider.GetRequiredService<OwnSchemaDbContext>().Model.GetDefaultSchema().ShouldBe("own");
    }

    [Fact]
    public async Task WithoutADefaultSchema_TheContextHasNone()
    {
        await using var provider = Build<OrdersDbContext>(_ => { });
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();

        context.Model.GetDefaultSchema().ShouldBeNull();
        RelationalOptionsExtension.Extract(context.GetService<IDbContextOptions>()).MigrationsHistoryTableSchema.ShouldBeNull();
    }

    [Fact]
    public void WithDefaultSchema_RefusesAnEmptySchema()
        => Should.Throw<System.ArgumentException>(() => new PostgresDbContextBuilder().WithDefaultSchema(" "));

    private static ServiceProvider Build<TContext>(System.Action<PostgresDbContextBuilder> configure)
        where TContext : DbContext
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Host"] = "db.local",
                ["Database:Database"] = "ShopDb",
                ["Database:Username"] = "shop",
                ["Database:Password"] = "secret",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddPostgresDbContext<TContext>(configuration, configure);
        return services.BuildServiceProvider();
    }
}
