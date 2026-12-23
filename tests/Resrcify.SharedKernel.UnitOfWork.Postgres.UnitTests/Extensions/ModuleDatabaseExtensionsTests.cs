using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Resrcify.SharedKernel.Abstractions.Health;
using Resrcify.SharedKernel.Abstractions.Modules;
using Resrcify.SharedKernel.Abstractions.UnitOfWork;
using Resrcify.SharedKernel.UnitOfWork.Migrations;
using Resrcify.SharedKernel.UnitOfWork.Postgres.Extensions;
using Resrcify.SharedKernel.UnitOfWork.Postgres.UnitTests.Models;
using Resrcify.SharedKernel.UnitOfWork.Postgres.UnitTests.Modules.Billing;
using Resrcify.SharedKernel.UnitOfWork.Postgres.UnitTests.Modules.Orders;
using Resrcify.SharedKernel.UnitOfWork.Primitives;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.UnitOfWork.Postgres.UnitTests.Extensions;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class ModuleDatabaseExtensionsTests
{
    [Fact]
    public async Task AddModuleDatabase_KeysTheModulesUnitOfWork_ByItsName_AndLeavesTheAppWithoutOne()
    {
        var builder = Builder(withModules: true);

        builder.AddModuleDatabase<OrdersDbContext>("orders");

        builder.Services.ShouldNotContain(descriptor => descriptor.ServiceType == typeof(IUnitOfWork) && !descriptor.IsKeyedService);
        await using var provider = builder.Services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredKeyedService<IUnitOfWork>("Orders").ShouldBeOfType<UnitOfWork<OrdersDbContext>>();
    }

    [Fact]
    public void AddModuleDatabase_KeepsTheAppsOwnUnitOfWork()
    {
        var builder = Builder(withModules: true);
        builder.Services.AddPostgresDbContext<TestDbContext>(builder.Configuration);

        builder.AddModuleDatabase<OrdersDbContext>("orders");
        builder.AddModuleDatabase<BillingDbContext>("billing");

        builder.Services
            .Where(descriptor => descriptor.ServiceType == typeof(IUnitOfWork) && !descriptor.IsKeyedService)
            .ShouldHaveSingleItem()
            .ImplementationType.ShouldBe(typeof(UnitOfWork<TestDbContext>));
        builder.Services
            .Where(descriptor => descriptor.ServiceType == typeof(IUnitOfWork) && descriptor.IsKeyedService)
            .Select(descriptor => descriptor.ServiceKey)
            .ShouldBe(["Orders", "Billing"]);
    }

    [Fact]
    public async Task AddModuleDatabase_PutsTheContextInItsSchema()
    {
        var builder = Builder(withModules: true);

        builder.AddModuleDatabase<OrdersDbContext>("orders");

        await using var provider = builder.Services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<OrdersDbContext>().Model.GetDefaultSchema().ShouldBe("orders");
    }

    [Fact]
    public async Task AddModuleDatabase_TagsItsHealthChecks_WithTheModule()
    {
        var builder = Builder(withModules: true);

        builder.AddModuleDatabase<OrdersDbContext>("orders");

        await using var provider = builder.Services.BuildServiceProvider();
        var checks = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations;
        checks.Select(check => check.Name).ShouldBe(["postgres-Orders", "outbox-Orders"], ignoreOrder: true);
        checks.ShouldAllBe(check => check.Tags.Contains(HealthTags.Ready) && check.Tags.Contains("module:Orders"));
    }

    [Fact]
    public void AddModuleDatabase_MigratesTheContext_OnStart()
    {
        var builder = Builder(withModules: true);

        builder.AddModuleDatabase<OrdersDbContext>("orders");

        builder.Services.ShouldContain(descriptor => descriptor.ServiceType == typeof(IHostedService)
            && descriptor.ImplementationType == typeof(MigrateOnStartupService<OrdersDbContext>));
    }

    [Fact]
    public void AddModuleDatabase_WithoutModules_IsRefused()
        => Should.Throw<InvalidOperationException>(() => Builder(withModules: false).AddModuleDatabase<OrdersDbContext>("orders"))
            .Message.ShouldContain("hosts no modules");

    [Fact]
    public void AddModuleDatabase_ForAContextNoListedModuleOwns_IsRefused()
        => Should.Throw<InvalidOperationException>(() => Builder(withModules: true).AddModuleDatabase<TestDbContext>("test"))
            .Message.ShouldContain("No listed module owns");

    [Fact]
    public void AddModuleDatabase_TwiceForOneModule_IsRefused()
    {
        var builder = Builder(withModules: true);
        builder.AddModuleDatabase<OrdersDbContext>("orders");

        Should.Throw<InvalidOperationException>(() => builder.AddModuleDatabase<OwnSchemaDbContext>("orders"))
            .Message.ShouldContain("has a database already");
    }

    private static HostApplicationBuilder Builder(bool withModules)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Database:Host"] = "db.local",
            ["Database:Database"] = "ShopDb",
            ["Database:Username"] = "shop",
            ["Database:Password"] = "secret",
        });
        builder.Services.AddLogging();
        if (withModules)
            builder.Services.AddModuleScope(new ModuleScope([
                new Module("Orders", typeof(OrdersDbContext).Namespace!),
                new Module("Billing", typeof(BillingDbContext).Namespace!),
            ]));
        return builder;
    }

    private sealed class Module(
        string name,
        string ownedNamespace)
        : IAppModule
    {
        public string Name { get; } = name;

        public IReadOnlyList<string> Namespaces { get; } = [ownedNamespace];
    }
}
