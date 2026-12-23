using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Abstractions.Modules;
using Resrcify.SharedKernel.Mediator.Extensions;
using Resrcify.SharedKernel.Observability.Extensions;
using Resrcify.SharedKernel.Observability.UnitTests.TelemetryCapture;
using Resrcify.SharedKernel.Results.Primitives;
using Serilog.Core;
using Serilog.Events;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Observability.UnitTests.Logging;

/// <summary>
/// A module's work logs with the <c>Module</c> property through the service's Serilog logger: the mediator's logging
/// scope becomes a property of every line its handler writes. In <see cref="TelemetryCollection"/>: it builds a host's
/// logger.
/// </summary>
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
[Collection(TelemetryCollection.Name)]
public sealed class HostLoggerFactoryModulePropertyTests
{
    [Fact]
    public async Task AModulesHandler_LogsWithTheModuleProperty()
    {
        var sink = new CollectingSink();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<ILogEventSink>(sink);
        services.AddServiceTelemetry(
            Telemetry.ServiceName,
            Telemetry.Configuration(),
            options =>
            {
                options.Tracing = false;
                options.Metrics = false;
            });
        var modules = new ModuleScope([new ReportsModule()]);
        services.AddModuleScope(modules);
        services.AddMediator(cfg => cfg.RegisterServicesFromAssemblies(modules.Owns, typeof(HostLoggerFactoryModulePropertyTests).Assembly));
        await using var provider = services.BuildServiceProvider();

        await using (var scope = provider.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<ISender>().Send(new RunReportCommand(), TestContext.Current.CancellationToken);

        var line = sink.Events.Single(logEvent => logEvent.MessageTemplate.Text == RunReportCommandHandler.Message);
        line.Properties[ModuleTelemetry.LogProperty].ShouldBe(new ScalarValue("Reports"));
    }

    private sealed class ReportsModule
        : IAppModule
    {
        public string Name => "Reports";

        public IReadOnlyList<string> Namespaces { get; } = [typeof(RunReportCommand).Namespace!];
    }
}

/// <summary>A command of the Reports test module; its handler logs <see cref="RunReportCommandHandler.Message"/>.</summary>
internal sealed record RunReportCommand
    : ICommand;

internal sealed class RunReportCommandHandler(ILogger<RunReportCommandHandler> logger)
    : ICommandHandler<RunReportCommand>
{
    public const string Message = "running the report";

    public Task<Result> Handle(
        RunReportCommand request,
        CancellationToken cancellationToken)
    {
        if (logger.IsEnabled(LogLevel.Information))
            logger.LogInformation(Message);
        return Task.FromResult(Result.Success());
    }
}
