using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Resrcify.SharedKernel.Abstractions.Modules;
using Resrcify.SharedKernel.Observability.Configuration;
using Resrcify.SharedKernel.Observability.Logging;
using Resrcify.SharedKernel.Observability.Modules;
using Serilog;
using Serilog.Debugging;

namespace Resrcify.SharedKernel.Observability.Extensions;

public static class ServiceTelemetryServiceCollectionExtensions
{
    private const string OtlpTracesPath = "v1/traces";

    private const string PrometheusExporterType =
        "OpenTelemetry.Exporter.PrometheusAspNetCoreOptions, OpenTelemetry.Exporter.Prometheus.AspNetCore";

    /// <summary>
    /// Wires the service's telemetry the same way in every service: OpenTelemetry tracing and metrics (ASP.NET Core,
    /// HttpClient, the runtime, every SharedKernel source and meter, Rebus.Diagnostics, Quartz), the Prometheus
    /// exporter (map its endpoint with <c>MapServiceMetrics()</c>), traces over OTLP when
    /// <c>Observability:OtlpEndpoint</c> is set, and Serilog from the <c>Serilog</c> section with every event carrying
    /// its <c>TraceId</c> and <c>SpanId</c> (no <c>Serilog.Enrichers.Span</c> / <c>"WithSpan"</c> needed) and
    /// destructuring bounded (4 levels, 20 items, 1,024 characters). Npgsql's spans are traced too. Each part can be
    /// turned off, and more sources, meters or anything else added, through <paramref name="configure"/>. In an app
    /// hosting modules (their scope registered before this call), each listed <see cref="ITelemetryModule"/> then adds
    /// its own part, in the app's order.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="serviceName">The service's name on its traces and metrics (<c>service.name</c>), e.g. <c>"shardmanagement"</c>.</param>
    /// <param name="configuration">The configuration holding the <c>Observability</c> and <c>Serilog</c> sections.</param>
    /// <param name="configure">Changes to the defaults.</param>
    /// <exception cref="InvalidOperationException">
    /// The Prometheus exporter is on but the service doesn't reference <c>OpenTelemetry.Exporter.Prometheus.AspNetCore</c>.
    /// </exception>
    public static IServiceCollection AddServiceTelemetry(
        this IServiceCollection services,
        string serviceName,
        IConfiguration configuration,
        Action<ServiceTelemetryOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);
        ArgumentNullException.ThrowIfNull(configuration);

        var options = new ServiceTelemetryOptions();
        configure?.Invoke(options);
        // In an app hosting modules (registered before this call): each module's own part, in the app's order.
        ConfigureModules(services, options);

        // Read by the tracing filter below and by UseServiceRequestLogging, so both leave out the same requests.
        var untraced = new UntracedRequests(options.UntracedPaths);
        services.Replace(ServiceDescriptor.Singleton(untraced));

        var section = configuration.GetSection(ObservabilityOptions.SectionName);
        services
            .AddOptions<ObservabilityOptions>()
            .Bind(section)
            .Validate(
                observability => observability.IsValid,
                $"{ObservabilityOptions.SectionName}:{nameof(ObservabilityOptions.OtlpEndpoint)} must be empty or an absolute http(s) URI.")
            .ValidateOnStart();

        if (options.Logging)
            AddSerilog(services, configuration, options);

        if (options.Tracing || options.Metrics)
            AddOpenTelemetry(services, serviceName, section.Get<ObservabilityOptions>(), options, untraced);

        return services;
    }

    private static void ConfigureModules(
        IServiceCollection services,
        ServiceTelemetryOptions options)
    {
        var modules = services.FindModuleScope();
        if (modules is null)
            return;

        foreach (var module in modules.Modules.OfType<ITelemetryModule>())
            module.ConfigureTelemetry(options);
    }

    private static void AddSerilog(
        IServiceCollection services,
        IConfiguration configuration,
        ServiceTelemetryOptions options)
    {
        // Serilog's own problems (a sink that can't be loaded, a bad configuration) would otherwise go nowhere.
        SelfLog.Enable(Console.Error);

        // The host's own logger behind its logger factory, not the static Log.Logger of the moment, so two hosts in one
        // process (a test's) each log as themselves and one's stop closes only its own logger; the first host's logger
        // is still Log.Logger, for the static API (see HostLoggerFactory).
        var firstAdded = services.Count;
        services.AddSerilog(
            (provider, logger) =>
            {
                // First, so the Serilog section's Destructure entries and ConfigureLogging override them.
                LimitDestructuring(logger, options);
                logger.ReadFrom
                    .Configuration(configuration)
                    // The sinks, enrichers and filters registered in the container join (a test host's log capture).
                    .ReadFrom.Services(provider)
                    .Enrich.With<TraceContextEnricher>();
                options.ConfigureLogging?.Invoke(logger);
            },
            preserveStaticLogger: true);
        HostLoggerFactory.Decorate(services, firstAdded);
    }

    // Bounds what a destructured property can add to a log line, unless an option is turned off (null).
    internal static void LimitDestructuring(
        LoggerConfiguration logger,
        ServiceTelemetryOptions options)
    {
        if (options.MaximumDestructuringDepth is { } depth)
            logger.Destructure.ToMaximumDepth(depth);
        if (options.MaximumDestructuredCollectionCount is { } count)
            logger.Destructure.ToMaximumCollectionCount(count);
        if (options.MaximumDestructuredStringLength is { } length)
            logger.Destructure.ToMaximumStringLength(length);
    }

    private static void AddOpenTelemetry(
        IServiceCollection services,
        string serviceName,
        ObservabilityOptions? observability,
        ServiceTelemetryOptions options,
        UntracedRequests untraced)
    {
        var builder = services
            .AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName));

        if (options.Tracing)
            builder.WithTracing(tracing => ConfigureTracing(tracing, options, untraced, observability?.OtlpEndpointUri));

        if (options.Tracing && options.OtlpExporter && observability?.OtlpEndpointUri is { } otlpEndpoint)
            services.PostConfigure<OtlpExporterOptions>(
                ServiceTelemetryOptions.OtlpExporterName,
                otlp => AppendTracesPathOverHttp(otlp, otlpEndpoint));

        if (!options.Metrics)
            return;

        if (options.PrometheusExporter)
            EnsurePrometheusExporterIsReferenced();
        builder.WithMetrics(metrics => ConfigureMetrics(metrics, options));
    }

    private static void ConfigureTracing(
        TracerProviderBuilder tracing,
        ServiceTelemetryOptions options,
        UntracedRequests untraced,
        Uri? otlpEndpoint)
    {
        if (options.AspNetCoreInstrumentation)
            tracing.AddAspNetCoreInstrumentation(aspNetCore => aspNetCore.Filter = context
                => !untraced.Contains(context.Request.Path));

        if (options.HttpClientInstrumentation)
            tracing.AddHttpClientInstrumentation();

        tracing.AddSource(SourceNames(options).ToArray());

        if (options.OtlpExporter && otlpEndpoint is not null)
            tracing.AddOtlpExporter(
                ServiceTelemetryOptions.OtlpExporterName,
                otlp => otlp.Endpoint = otlpEndpoint);

        options.ConfigureTracing?.Invoke(tracing);
    }

    // An endpoint set in code is used as is, which over HTTP/protobuf (switched on in the named options or through
    // OTEL_EXPORTER_OTLP_PROTOCOL) would post to the collector's root: give it the signal's path, as the exporter does
    // for an endpoint it reads from its environment variable. Runs after every Configure, once the protocol is known;
    // an endpoint the service set itself is left alone.
    private static void AppendTracesPathOverHttp(
        OtlpExporterOptions otlp,
        Uri configuredEndpoint)
    {
        if (otlp.Protocol != OtlpExportProtocol.HttpProtobuf || otlp.Endpoint != configuredEndpoint)
            return;

        var path = otlp.Endpoint.AbsolutePath;
        if (path.EndsWith(OtlpTracesPath, StringComparison.OrdinalIgnoreCase))
            return;

        otlp.Endpoint = new UriBuilder(otlp.Endpoint) { Path = $"{path.TrimEnd('/')}/{OtlpTracesPath}" }.Uri;
    }

    private static void ConfigureMetrics(
        MeterProviderBuilder metrics,
        ServiceTelemetryOptions options)
    {
        if (options.AspNetCoreInstrumentation)
            metrics.AddAspNetCoreInstrumentation();

        if (options.HttpClientInstrumentation)
            metrics.AddHttpClientInstrumentation();

        if (options.RuntimeInstrumentation)
            metrics.AddRuntimeInstrumentation();

        metrics.AddMeter(MeterNames(options).ToArray());

        if (options.PrometheusExporter)
            AddPrometheusExporter(metrics);

        options.ConfigureMetrics?.Invoke(metrics);
    }

    private static IEnumerable<string> SourceNames(
        ServiceTelemetryOptions options)
    {
        var names = BuiltInNames(options);
        if (options.NpgsqlInstrumentation)
            names = names.Append(TelemetrySources.Npgsql);
        return names
            .Concat(options.ActivitySources)
            .Distinct(StringComparer.Ordinal);
    }

    private static IEnumerable<string> MeterNames(
        ServiceTelemetryOptions options)
        => BuiltInNames(options).Concat(options.Meters);

    // The sources and meters share their names.
    private static IEnumerable<string> BuiltInNames(
        ServiceTelemetryOptions options)
    {
        if (options.SharedKernelInstrumentation)
        {
            yield return TelemetrySources.SharedKernel;
            yield return TelemetrySources.RebusDiagnostics;
        }

        if (options.QuartzInstrumentation)
            yield return TelemetrySources.Quartz;
    }

    // The exporter's assembly is the service's own reference (see the csproj): say so at start-up, rather than fail
    // with a missing assembly when the meter provider is first built.
    private static void EnsurePrometheusExporterIsReferenced()
    {
        if (Type.GetType(PrometheusExporterType, throwOnError: false) is null)
            throw new InvalidOperationException(
                "AddServiceTelemetry exports metrics to Prometheus, but the service doesn't reference the " +
                "OpenTelemetry.Exporter.Prometheus.AspNetCore package: add it, or turn the exporter off " +
                "(options.PrometheusExporter = false).");
    }

    // Kept apart, so the exporter's assembly is only loaded once it is known to be there.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AddPrometheusExporter(
        MeterProviderBuilder metrics)
        => metrics.AddPrometheusExporter();
}
