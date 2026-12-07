using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Resrcify.SharedKernel.Abstractions.Modules;
using Resrcify.SharedKernel.Web.Abstractions;
using Resrcify.SharedKernel.Web.Extensions;
using Resrcify.SharedKernel.Web.Modules;
using Resrcify.SharedKernel.Web.UnitTests.Modules.Billing;
using Resrcify.SharedKernel.Web.UnitTests.Modules.Billing.Invoices;
using Resrcify.SharedKernel.Web.UnitTests.Modules.Orders;
using Resrcify.SharedKernel.Web.UnitTests.Modules.Shipping;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Web.UnitTests.Modules;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class ModuleEndpointExtensionsTests
{
    private const string AdminRole = "Admin";

    private static readonly System.Reflection.Assembly Assembly = typeof(OrdersEndpoint).Assembly;

    [Fact]
    public void AddModuleEndpoints_RegistersTheEndpointsTheModuleOwns_Only()
    {
        var builder = WebApplication.CreateBuilder();
        var orders = new QuietModule("Orders", typeof(OrdersEndpoint).Namespace!);
        var billing = new QuietModule("Billing", typeof(BillingEndpoint).Namespace!);
        builder.AddModules(orders, billing);

        builder.Services.AddModuleEndpoints(billing, Assembly);

        Registered(builder.Services).ShouldBe([typeof(BillingEndpoint), typeof(InvoicesEndpoint)]);
    }

    [Fact]
    public void AddModuleEndpoints_LeavesTheEndpointsOfALongerPrefix_ToItsModule()
    {
        var builder = WebApplication.CreateBuilder();
        var billing = new QuietModule("Billing", typeof(BillingEndpoint).Namespace!);
        var invoices = new QuietModule("Invoices", typeof(InvoicesEndpoint).Namespace!);
        builder.AddModules(billing, invoices);

        builder.Services.AddModuleEndpoints(billing, Assembly);

        Registered(builder.Services).ShouldBe([typeof(BillingEndpoint)]);
    }

    [Fact]
    public void AddModuleEndpoints_EachModuleInTurn_RegistersThemModuleByModule()
    {
        var builder = WebApplication.CreateBuilder();
        var shipping = new QuietModule("Shipping", typeof(ShippingEndpoint).Namespace!);
        var orders = new QuietModule("Orders", typeof(OrdersEndpoint).Namespace!);
        builder.AddModules(shipping, orders);

        builder.Services
            .AddModuleEndpoints(shipping, Assembly)
            .AddModuleEndpoints(orders, Assembly)
            .AddModuleEndpoints(shipping, Assembly);

        Registered(builder.Services).ShouldBe([typeof(ShippingEndpoint), typeof(OrdersEndpoint)]);
    }

    [Fact]
    public void AddModuleEndpoints_WithoutModules_RegistersTheEndpointsWithinTheModulesNamespaces()
    {
        var services = new ServiceCollection();

        services.AddModuleEndpoints(new QuietModule("Billing", typeof(BillingEndpoint).Namespace!), Assembly);

        Registered(services).ShouldBe([typeof(BillingEndpoint), typeof(InvoicesEndpoint)]);
    }

    [Fact]
    public void AddModuleEndpoints_ForAModuleTheAppDoesntList_IsRefused()
    {
        var builder = WebApplication.CreateBuilder();
        builder.AddModules(new QuietModule("Orders", typeof(OrdersEndpoint).Namespace!));

        Should.Throw<InvalidOperationException>(() => builder.Services.AddModuleEndpoints(
                new QuietModule("Shipping", typeof(ShippingEndpoint).Namespace!),
                Assembly))
            .Message.ShouldContain("'Shipping' isn't one of the app's modules");
    }

    [Fact]
    public void MapModuleEndpoints_MapsTheModulesEndpoints_Alone()
    {
        var builder = WebApplication.CreateBuilder();
        var orders = new QuietModule("Orders", typeof(OrdersEndpoint).Namespace!);
        var shipping = new QuietModule("Shipping", typeof(ShippingEndpoint).Namespace!);
        builder.AddModules(orders, shipping);
        builder.Services.AddEndpoints(Assembly);
        var app = builder.Build();

        app.MapModuleEndpoints(orders);

        Routes(app).ShouldBe(["/modules/orders"]);
    }

    [Fact]
    public void MapModuleEndpoints_FromEachModulesMap_MapsEveryModulesEndpoints_InTheListsOrder()
    {
        var builder = WebApplication.CreateBuilder();
        var shipping = new EndpointModule("Shipping", typeof(ShippingEndpoint).Namespace!);
        var orders = new EndpointModule("Orders", typeof(OrdersEndpoint).Namespace!);
        builder.AddModules(shipping, orders);
        var app = builder.Build();

        app.MapModules();

        Routes(app).ShouldBe(["/modules/shipping", "/modules/orders"]);
    }

    [Fact]
    public void MapModuleEndpoints_IntoAGroupRequiringAPolicy_PutsTheModulesRoutesBehindIt_AndNoOther()
    {
        var builder = WebApplication.CreateBuilder();
        var orders = new EndpointModule("Orders", typeof(OrdersEndpoint).Namespace!)
        {
            Policy = policy => policy.RequireRole(AdminRole),
        };
        var shipping = new EndpointModule("Shipping", typeof(ShippingEndpoint).Namespace!);
        builder.AddModules(orders, shipping);
        var app = builder.Build();

        app.MapModules();

        var endpoints = RouteEndpoints(app);
        var ordersPolicy = endpoints
            .Single(endpoint => endpoint.RoutePattern.RawText == "/modules/orders")
            .Metadata
            .GetMetadata<AuthorizationPolicy>();
        ordersPolicy.ShouldNotBeNull();
        ordersPolicy.Requirements
            .OfType<Microsoft.AspNetCore.Authorization.Infrastructure.RolesAuthorizationRequirement>()
            .ShouldHaveSingleItem()
            .AllowedRoles.ShouldBe([AdminRole]);
        endpoints
            .Single(endpoint => endpoint.RoutePattern.RawText == "/modules/shipping")
            .Metadata
            .GetMetadata<AuthorizationPolicy>()
            .ShouldBeNull();
    }

    [Fact]
    public void MapModuleEndpoints_WithoutModules_MapsTheRegisteredEndpointsWithinTheModulesNamespaces()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddEndpoints(Assembly);
        var app = builder.Build();

        app.MapModuleEndpoints(new QuietModule("Billing", typeof(BillingEndpoint).Namespace!));

        Routes(app).ShouldBe(["/modules/billing", "/modules/billing/invoices"]);
    }

    [Fact]
    public void MapModuleEndpoints_ForAModuleTheAppDoesntList_IsRefused()
    {
        var builder = WebApplication.CreateBuilder();
        builder.AddModules(new QuietModule("Orders", typeof(OrdersEndpoint).Namespace!));
        var app = builder.Build();

        Should.Throw<InvalidOperationException>(() => app.MapModuleEndpoints(
                new QuietModule("Shipping", typeof(ShippingEndpoint).Namespace!)))
            .Message.ShouldContain("'Shipping' isn't one of the app's modules");
    }

    private static List<Type?> Registered(IServiceCollection services)
        => [.. services
            .Where(descriptor => descriptor.ServiceType == typeof(IEndpoint))
            .Select(descriptor => descriptor.ImplementationType)];

    private static List<RouteEndpoint> RouteEndpoints(IEndpointRouteBuilder app)
        => [.. app.DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()];

    private static List<string?> Routes(IEndpointRouteBuilder app)
        => [.. RouteEndpoints(app).Select(endpoint => endpoint.RoutePattern.RawText)];

    /// <summary>
    /// A module registering and mapping its own endpoints, behind <see cref="Policy"/> when it has one (a group without
    /// a prefix requiring it).
    /// </summary>
    private sealed class EndpointModule(
        string name,
        params string[] namespaces)
        : IWebAppModule
    {
        public string Name { get; } = name;

        public IReadOnlyList<string> Namespaces { get; } = namespaces;

        public Action<AuthorizationPolicyBuilder>? Policy { get; init; }

        public void Register(IHostApplicationBuilder builder)
            => builder.Services.AddModuleEndpoints(this, Assembly);

        public void Map(IEndpointRouteBuilder endpoints)
        {
            if (Policy is null)
            {
                endpoints.MapModuleEndpoints(this);
                return;
            }

            var group = endpoints.MapGroup(string.Empty);
            group.RequireAuthorization(Policy);
            group.MapModuleEndpoints(this);
        }
    }

    /// <summary>A module whose hooks do nothing: the test calls the extensions for it.</summary>
    private sealed class QuietModule(
        string name,
        params string[] namespaces)
        : IWebAppModule
    {
        public string Name { get; } = name;

        public IReadOnlyList<string> Namespaces { get; } = namespaces;

        public void Register(IHostApplicationBuilder builder)
        {
            // The test registers the endpoints itself.
        }

        public void Map(IEndpointRouteBuilder endpoints)
        {
            // The test maps the endpoints itself.
        }
    }
}
