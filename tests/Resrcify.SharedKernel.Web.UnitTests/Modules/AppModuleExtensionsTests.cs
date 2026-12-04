using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Resrcify.SharedKernel.Abstractions.Modules;
using Resrcify.SharedKernel.Web.Abstractions;
using Resrcify.SharedKernel.Web.Extensions;
using Resrcify.SharedKernel.Web.Modules;
using Resrcify.SharedKernel.Web.UnitTests.Modules.Orders;
using Resrcify.SharedKernel.Web.UnitTests.Modules.Shipping;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Web.UnitTests.Modules;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class AppModuleExtensionsTests
{
    private const string OrdersNamespace = "Resrcify.SharedKernel.Web.UnitTests.Modules.Orders";

    [Fact]
    public void AddModules_RegistersEachModule_InTheListsOrder_WithTheScopeAlreadyThere()
    {
        var calls = new List<string>();
        var builder = WebApplication.CreateBuilder();
        var first = new RecordingModule("First", calls);
        var second = new RecordingModule("Second", calls);

        var scope = builder.AddModules(first, second);

        calls.ShouldBe(["register First", "register Second"]);
        first.SawScope.ShouldBeSameAs(scope);
        second.SawScope.ShouldBeSameAs(scope);
        scope.Modules.ShouldBe([first, second]);
        builder.Services.FindModuleScope().ShouldBeSameAs(scope);
    }

    [Fact]
    public void AddModules_Twice_IsRefused()
    {
        var builder = WebApplication.CreateBuilder();
        builder.AddModules(new RecordingModule("First", []));

        Should.Throw<InvalidOperationException>(() => builder.AddModules(new RecordingModule("Second", [])));
    }

    [Fact]
    public void MapModules_MapsEachModule_InTheListsOrder()
    {
        var calls = new List<string>();
        var builder = WebApplication.CreateBuilder();
        builder.AddModules(new RecordingModule("First", calls), new RecordingModule("Second", calls));
        var app = builder.Build();
        calls.Clear();

        app.MapModules();

        calls.ShouldBe(["map First", "map Second"]);
    }

    [Fact]
    public void MapModules_WithoutModules_IsRefused()
    {
        var app = WebApplication.CreateBuilder().Build();

        Should.Throw<InvalidOperationException>(() => app.MapModules())
            .Message.ShouldContain("AddModules");
    }

    [Fact]
    public void AddEndpoints_InAnAppWithModules_RegistersTheEndpointsItsModulesOwnOnly()
    {
        var builder = WebApplication.CreateBuilder();
        builder.AddModules(new RecordingModule("Orders", [], OrdersNamespace));

        builder.Services.AddEndpoints(typeof(OrdersEndpoint).Assembly);

        var endpoints = builder.Services
            .Where(descriptor => descriptor.ServiceType == typeof(IEndpoint))
            .Select(descriptor => descriptor.ImplementationType)
            .ToList();
        endpoints.ShouldBe([typeof(OrdersEndpoint)]);
    }

    [Fact]
    public void MapEndpoints_InAnAppWithModules_MapsTheEndpointsItsModulesOwnOnly_ThoughRegisteredBeforeThem()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddEndpoints(typeof(OrdersEndpoint).Assembly);
        builder.AddModules(new RecordingModule("Orders", [], OrdersNamespace));
        var app = builder.Build();

        app.MapEndpoints();

        var routes = Routes(app);
        routes.ShouldContain("/modules/orders");
        routes.ShouldNotContain("/modules/shipping");
    }

    [Fact]
    public void MapEndpoints_WithoutModules_MapsEveryEndpoint()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddEndpoints(typeof(OrdersEndpoint).Assembly);
        var app = builder.Build();

        app.MapEndpoints();

        Routes(app).ShouldContain("/modules/orders");
        Routes(app).ShouldContain("/modules/shipping");
        typeof(ShippingEndpoint).Namespace.ShouldNotBe(OrdersNamespace);
    }

    private static List<string?> Routes(IEndpointRouteBuilder app)
        => [.. app.DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(endpoint => endpoint.RoutePattern.RawText)];

    private sealed class RecordingModule(
        string name,
        List<string> calls,
        params string[] namespaces)
        : IWebAppModule
    {
        public string Name { get; } = name;

        public IReadOnlyList<string> Namespaces { get; } = namespaces;

        public ModuleScope? SawScope { get; private set; }

        public void Register(IHostApplicationBuilder builder)
        {
            SawScope = builder.Services.FindModuleScope();
            calls.Add($"register {Name}");
        }

        public void Map(IEndpointRouteBuilder endpoints)
            => calls.Add($"map {Name}");
    }
}
