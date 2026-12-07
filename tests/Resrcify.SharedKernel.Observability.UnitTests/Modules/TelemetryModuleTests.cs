using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Trace;
using Resrcify.SharedKernel.Abstractions.Modules;
using Resrcify.SharedKernel.Observability.Configuration;
using Resrcify.SharedKernel.Observability.Extensions;
using Resrcify.SharedKernel.Observability.Modules;
using Resrcify.SharedKernel.Observability.UnitTests.TelemetryCapture;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Observability.UnitTests.Modules;

/// <summary>
/// <c>AddServiceTelemetry</c> in an app hosting modules: each listed <see cref="ITelemetryModule"/> adds its part, in the
/// list's order, after the app's own <c>configure</c>.
/// </summary>
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
[Collection(TelemetryCollection.Name)]
public sealed class TelemetryModuleTests
{
    private const string CacheSource = "Tests.Modules.Cache";

    [Fact]
    public void AddServiceTelemetry_AsksEachTelemetryModule_InTheListsOrder_AfterTheAppsConfigure()
    {
        var calls = new List<string>();
        var services = new ServiceCollection();
        services.AddModuleScope(new ModuleScope(
        [
            new TelemetryModule("Health", calls),
            new PlainModule("Users"),
            new TelemetryModule("Cache", calls),
        ]));

        services.AddServiceTelemetry(
            Telemetry.ServiceName,
            Telemetry.Configuration(),
            _ => calls.Add("app"));

        calls.ShouldBe(["app", "Health", "Cache"]);
    }

    [Fact]
    public void AddServiceTelemetry_ATelemetryModulesPart_IsWired()
    {
        var exported = new List<Activity>();
        var services = new ServiceCollection();
        services.AddModuleScope(new ModuleScope(
        [
            new TelemetryModule("Cache", [], telemetry => telemetry.ActivitySources.Add(CacheSource)),
        ]));
        services.AddServiceTelemetry(
            Telemetry.ServiceName,
            Telemetry.Configuration(),
            options => options.ConfigureTracing = tracing => tracing.AddInMemoryExporter(exported));
        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<TracerProvider>();

        using (var source = new ActivitySource(CacheSource))
        using (source.StartActivity("operation"))
        {
            // The activity ends here.
        }

        exported.ShouldContain(activity => activity.Source.Name == CacheSource);
    }

    [Fact]
    public void AddServiceTelemetry_WithoutModules_AsksNoModule()
    {
        var calls = new List<string>();
        var services = new ServiceCollection();

        services.AddServiceTelemetry(
            Telemetry.ServiceName,
            Telemetry.Configuration(),
            _ => calls.Add("app"));

        calls.ShouldBe(["app"]);
    }

    [Fact]
    public void AddServiceTelemetry_BeforeTheModulesAreRegistered_AsksNone()
    {
        var calls = new List<string>();
        var services = new ServiceCollection();

        services.AddServiceTelemetry(Telemetry.ServiceName, Telemetry.Configuration());
        services.AddModuleScope(new ModuleScope([new TelemetryModule("Health", calls)]));

        calls.ShouldBeEmpty();
    }

    private sealed class TelemetryModule(
        string name,
        List<string> calls,
        Action<ServiceTelemetryOptions>? configure = null)
        : ITelemetryModule
    {
        public string Name { get; } = name;

        public IReadOnlyList<string> Namespaces { get; } = [];

        public void ConfigureTelemetry(ServiceTelemetryOptions telemetry)
        {
            calls.Add(Name);
            configure?.Invoke(telemetry);
        }
    }

    private sealed class PlainModule(string name)
        : IAppModule
    {
        public string Name { get; } = name;

        public IReadOnlyList<string> Namespaces { get; } = [];
    }
}
