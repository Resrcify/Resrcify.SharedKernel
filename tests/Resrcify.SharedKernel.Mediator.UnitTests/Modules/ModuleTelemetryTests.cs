using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Metrics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Abstractions.Modules;
using Resrcify.SharedKernel.Mediator.Diagnostics;
using Resrcify.SharedKernel.Mediator.Extensions;
using Resrcify.SharedKernel.Mediator.Modules;
using Resrcify.SharedKernel.Mediator.UnitTests.Modules.Billing;
using Resrcify.SharedKernel.Mediator.UnitTests.Modules.Orders;
using Resrcify.SharedKernel.Mediator.UnitTests.Recorders;
using Resrcify.SharedKernel.Mediator.UnitTests.TelemetryCapture;
using Resrcify.SharedKernel.Results.Primitives;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Mediator.UnitTests.Modules;

/// <summary>
/// The module tag on a module's requests: on their span and duration, and as a logging scope around them. Listeners are
/// process-wide: the tests run alone (<see cref="MediatorTelemetryCollection"/>).
/// </summary>
[Collection(MediatorTelemetryCollection.Name)]
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class ModuleTelemetryTests : IDisposable
{
    private readonly ConcurrentQueue<Activity> _activities = new();
    private readonly ConcurrentQueue<Dictionary<string, object?>> _durations = new();
    private readonly ActivityListener _activityListener;
    private readonly MeterListener _meterListener;

    public ModuleTelemetryTests()
    {
        _activityListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == MediatorDiagnostics.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => _activities.Enqueue(activity),
        };
        ActivitySource.AddActivityListener(_activityListener);

        _meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == MediatorDiagnostics.MeterName)
                    listener.EnableMeasurementEvents(instrument);
            },
        };
        _meterListener.SetMeasurementEventCallback<double>((_, _, tags, _) =>
            _durations.Enqueue(tags.ToArray().ToDictionary(tag => tag.Key, tag => tag.Value, StringComparer.Ordinal)));
        _meterListener.Start();
    }

    [Fact]
    public async Task AModulesRequest_IsTaggedWithItsModule_OnItsSpanAndItsDuration()
    {
        using var logs = new ScopeRecordingLoggerProvider();
        await using var provider = Build(logs, withModules: true);

        await SendAsync(provider, new PlaceOrder("book"));

        _activities
            .Single(activity => activity.DisplayName == nameof(PlaceOrder))
            .GetTagItem(ModuleTelemetry.Tag)
            .ShouldBe("Orders");
        _durations
            .Single(tags => Equals(tags["request"], nameof(PlaceOrder)))[ModuleTelemetry.Tag]
            .ShouldBe("Orders");
    }

    [Fact]
    public async Task AModulesRequest_RunsInALoggingScopeNamingItsModule()
    {
        using var logs = new ScopeRecordingLoggerProvider();
        await using var provider = Build(logs, withModules: true);

        await SendAsync(provider, new ChargeCard());

        logs.ModulesOf(ProbeBehavior.Message).ShouldBe(["Billing"]);
    }

    [Fact]
    public async Task WithoutModules_ThereIsNoModuleTagOrScope()
    {
        using var logs = new ScopeRecordingLoggerProvider();
        await using var provider = Build(logs, withModules: false);

        await SendAsync(provider, new ChargeCard());

        _durations
            .Single(tags => Equals(tags["request"], nameof(ChargeCard)))
            .ShouldNotContainKey(ModuleTelemetry.Tag);
        logs.ModulesOf(ProbeBehavior.Message).ShouldBe([null]);
    }

    public void Dispose()
    {
        _activityListener.Dispose();
        _meterListener.Dispose();
    }

    private static ServiceProvider Build(
        ScopeRecordingLoggerProvider logs,
        bool withModules)
    {
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.AddProvider(logs));
        services.AddSingleton(new CallLog());
        var modules = new ModuleScope([new Module("Orders", typeof(PlaceOrder)), new Module("Billing", typeof(ChargeCard))]);
        if (withModules)
            services.AddModuleScope(modules);
        services.AddMediator(cfg => cfg
            .RegisterServicesFromAssemblies(modules.Owns, typeof(ModuleTelemetryTests).Assembly)
            .AddOpenBehavior(typeof(ProbeBehavior<,>)));
        return services.BuildServiceProvider();
    }

    private static async Task SendAsync(
        ServiceProvider provider,
        IRequest<Result> request)
    {
        await using var scope = provider.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<ISender>().Send(request, CancellationToken.None)).IsSuccess.ShouldBeTrue();
    }

    private sealed class Module(
        string name,
        Type owned)
        : IAppModule
    {
        public string Name { get; } = name;

        public IReadOnlyList<string> Namespaces { get; } = [owned.Namespace!];
    }
}
