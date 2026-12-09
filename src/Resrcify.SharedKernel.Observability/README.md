# Resrcify.SharedKernel.Observability

`Resrcify.SharedKernel.Observability` wires a service's telemetry in one call, the same way in every service:
OpenTelemetry tracing and metrics, the Prometheus scrape endpoint, trace export over OTLP, and Serilog with logs that
lead to their trace.

## Table of Contents

- [Resrcify.SharedKernel.Observability](#resrcifysharedkernelobservability)
  - [Table of Contents](#table-of-contents)
  - [What you get](#what-you-get)
  - [Prerequisites](#prerequisites)
  - [Install](#install)
  - [Quick Start](#quick-start)
  - [Configuration](#configuration)
  - [One logger per host](#one-logger-per-host)
  - [The start of the pipeline: UseServiceDefaults](#the-start-of-the-pipeline-useservicedefaults)
  - [Request logging](#request-logging)
  - [Turning parts off, adding more](#turning-parts-off-adding-more)
  - [Moving a service to it: before and after](#moving-a-service-to-it-before-and-after)
  - [Related modules](#related-modules)

## What you get

`services.AddServiceTelemetry(serviceName, configuration, configure?)` (`Resrcify.SharedKernel.Observability.Extensions`):

- **Tracing**: ASP.NET Core (without the `/metrics` and `/health…` requests: `UntracedPaths`), HttpClient, every
  SharedKernel source (`Resrcify.SharedKernel.*`: the mediator, the outbox), Rebus.Diagnostics (the message bus' send
  and handle spans), Quartz 4 (a span per job run) and Npgsql (a span per database command; harmless without
  PostgreSQL). The service is named `serviceName` (`service.name`).
- **Metrics**: ASP.NET Core, HttpClient, the .NET runtime, every SharedKernel meter (the mediator, the outbox, the
  message bus), Rebus.Diagnostics and Quartz 4, exported to Prometheus.
- **OTLP**: traces exported to `Observability:OtlpEndpoint` when it is set (the section and key the services already
  have), nothing otherwise.
- **Serilog** as the logger: `ReadFrom.Configuration` (the `Serilog` section), Serilog's self-log to standard error,
  every event enriched with `TraceId` and `SpanId` (the names Serilog.Enrichers.Span uses, so `WithSpan` is redundant),
  and a destructured property (`{@...}`) bounded to 4 levels, 20 items a collection and 1,024 characters a string.
  Each host logs through its own logger: see [One logger per host](#one-logger-per-host).

**Modules** (5.1.0, an app hosting modules: the Web package's `AddModules`): the work a module's types do is marked
with the module's name by the packages that do it, and this package exports it as it is: a module's mediator request
carries the `module` tag on its span and on `mediator.request.duration`; its behaviors, its handler and a module's
integration event handler log in a logging scope whose `Module` property Serilog writes on every line; a module's
database health checks are tagged `module:<name>`. Nothing to configure.

A module with a part in the telemetry of its own (5.2.0, opt-in: a meter, a tracing source, a log filter, an
instrumentation) implements `ITelemetryModule` (`Resrcify.SharedKernel.Observability.Modules`):
`AddServiceTelemetry` asks each listed one, in the app's order, after the app's own `configure`, so the host needs no
loop. The modules are read when `AddServiceTelemetry` runs: call it after `AddModules`.

```csharp
internal sealed class CacheModule : IWebAppModule, ITelemetryModule
{
    public void ConfigureTelemetry(ServiceTelemetryOptions telemetry)
        => telemetry.ConfigureTracing += tracing => tracing.AddRedisInstrumentation();
    ...
}

builder.AddModules(new CacheModule(), ...);
builder.Services.AddServiceTelemetry("shop", builder.Configuration);
```

`app.MapServiceMetrics(path = "/metrics")` maps the Prometheus scrape endpoint, open to anonymous callers whatever the
authorization fallback policy.

`app.UseServiceRequestLogging(configure?)` logs one line per request with Serilog's request logging, leaving out the
probes and the scrape (the same `UntracedPaths` the tracing leaves out), at `Error` for a 5xx or an exception, with the
host, the client's IP, the user id and the request's trace: see [Request logging](#request-logging).

`app.UseServiceDefaults(configureRequestLogging?)` starts the pipeline with `UseServiceRequestLogging` and then
`UseExceptionHandler()`, the order they must have, in one call: see
[The start of the pipeline](#the-start-of-the-pipeline-useservicedefaults).

The SharedKernel sources and meters are matched by the wildcard `TelemetrySources.SharedKernel`
(`Resrcify.SharedKernel.*`), so the package depends on none of the other SharedKernel packages and a new source in
one of them is traced without a change here. `TelemetrySources.RebusDiagnostics` and `TelemetrySources.Quartz` are the
names those libraries publish (`RebusDiagnosticConstants`, `QuartzInstrumentation`); the tests hold them to it.

## Prerequisites

- .NET 11 SDK, an ASP.NET Core host.
- **The packages it wires come with it**: the OpenTelemetry host, instrumentation and OTLP exporter packages and the
  Serilog host packages (`Serilog.Extensions.Hosting`, `Serilog.Settings.Configuration`, `Serilog.AspNetCore`) are
  dependencies of this package, so NuGet gives the service at least the versions it was built against (a lower one
  is refused at restore, instead of a `MissingMethodException` at run time). A service references one itself only
  to move it higher.
- **The Prometheus exporter, referenced by the service.** `OpenTelemetry.Exporter.Prometheus.AspNetCore` is only
  ever published as a prerelease, which a stable package can't depend on (NU5104): the service references it. A
  missing one gets a message of its own at start-up, or set `PrometheusExporter = false`.
- A `Serilog` configuration section and the sinks it names (e.g. `Serilog.Sinks.Console`), as today.

## Install

```xml
<PackageReference Include="Resrcify.SharedKernel.Observability" Version="<latest>" />
<!-- A prerelease, so not a dependency of the package: the service references it. -->
<PackageReference Include="OpenTelemetry.Exporter.Prometheus.AspNetCore" Version="1.19.1-beta.1" />
```

The OpenTelemetry and Serilog host packages come with it. The sinks the `Serilog` section names
(`Serilog.Sinks.Console`, ...) are the service's.

## Quick Start

```csharp
// Infrastructure
services.AddServiceTelemetry("shardmanagement", configuration);   // Npgsql's spans included

// Program.cs
app.UseServiceDefaults();   // the request logging, then the exception handler: first, before anything else
app.UseRouting();
// ...
app.MapServiceMetrics();
```

## The start of the pipeline: UseServiceDefaults

Every service starts its pipeline with the same two middlewares, and their order matters: the request logging must
wrap the exception handler, so a request's line carries the status the client got and an exception's stack is logged
once (see [Request logging](#request-logging)). `app.UseServiceDefaults()` (`Resrcify.SharedKernel.Observability.Extensions`)
adds both, in that order:

```csharp
builder.Services.AddResultProblemDetails();     // Web: the problem details the exception handler answers with
// ... AddServiceTelemetry(...) in Infrastructure

var app = builder.Build();
app.UseServiceDefaults();                       // 1. UseServiceRequestLogging()  2. UseExceptionHandler()
app.UseHttpsRedirection();                      // the service's own middleware, inside both
app.UseStatusCodePages();
app.UseRouting();
app.UseCors("ServiceCors");
app.UseAuthentication();
app.UseAuthorization();
app.MapEndpoints();
app.MapHealthEndpoints();                       // Web
app.MapServiceMetrics();
```

- **Call it first.** What the service adds after it (HTTPS redirection, status code pages, routing, CORS,
  authentication, the endpoints) runs inside both, so its exceptions are answered and logged like an endpoint's.
- **`configureRequestLogging`** is `UseServiceRequestLogging`'s `configure`:
  `app.UseServiceDefaults(logging => logging.GetLevel = ...)`.
- **The exception handler is ASP.NET Core's `UseExceptionHandler()`**, answering with what the service registered:
  SharedKernel's problem details with `services.AddResultProblemDetails()` (Resrcify.SharedKernel.Web). This package
  doesn't reference Web: the handler is registered by the service, and `UseExceptionHandler()` finds it. Without
  `AddResultProblemDetails()` (or `AddProblemDetails()`, or an `ExceptionHandlerOptions` path), `UseExceptionHandler()`
  throws when the pipeline is built, as it does on its own.
- **Not in it**: the endpoints SharedKernel maps, `MapHealthEndpoints()` (Web) and `MapServiceMetrics()`. An
  endpoint's place in `Program.cs` doesn't change anything (routing finds it wherever it was mapped), so there is no
  order to get wrong; each takes its own options (SwgohApi's health paths) and returns its builder for conventions;
  and the health endpoints are Web's, which this package doesn't reference. The service's own middleware (HTTPS
  redirection, status code pages, CORS, authentication, routing) stays the service's.
- **A second request logging is refused** with an `InvalidOperationException` when the pipeline is built:
  `UseServiceDefaults()` called twice, or together with `UseServiceRequestLogging()` (before or after it), would log
  every request twice. The pipeline remembers what added it (in `IApplicationBuilder.Properties`); a branch built after
  it (`UseWhen`, `Map`) inherits that. A `UseExceptionHandler()` of the service's own, before or after it, isn't looked
  for: ASP.NET Core leaves no dependable trace of it, and it is harmless (the handler nearest the endpoint answers,
  the other never sees the exception), so delete it when moving to the one call.

It replaces the two lines every service wrote by hand, `app.UseServiceRequestLogging(); app.UseExceptionHandler();`.
A service that must put something of its own between them (none does today) keeps calling them itself, in this order,
the request logging first:

```csharp
app.UseServiceRequestLogging();
app.UseExceptionHandler();
```

## Configuration

```json
{
  "Observability": {
    "OtlpEndpoint": "http://tempo.monitoring:4317"
  },
  "Serilog": {
    "Using": [ "Serilog.Sinks.Console" ],
    "WriteTo": [ { "Name": "Console" } ]
  }
}
```

`Observability:OtlpEndpoint` is bound to `ObservabilityOptions` and validated at start-up: empty, or an absolute
`http`/`https` URI. Anything else about the OTLP exporter (protocol, headers) is set on its named options:
`services.Configure<OtlpExporterOptions>(ServiceTelemetryOptions.OtlpExporterName, otlp => …)`. Switched to HTTP/protobuf
(there or by `OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf`), the configured endpoint gets the traces path, so
`http://tempo.monitoring:4318` posts to `http://tempo.monitoring:4318/v1/traces`; an endpoint set on the named options
is used as is.

Logs carry `TraceId` and `SpanId` as properties: a JSON formatter writes them, a text template shows them with
`{TraceId}`. **`Serilog.Enrichers.Span` / `"WithSpan"` is redundant**: drop the package reference, and
`"Serilog.Enrichers.Span"` from `Serilog:Using` and `"WithSpan"` from `Serilog:Enrich` in the configuration (a property
already set is kept, so leaving it changes nothing but costs a package).

A destructured property (`{@Payload}`) is bounded by default, so a whole event message destructured by mistake (a
Sentinel change event is ~100 KB) stays a few KB: 4 levels deep (`MaximumDestructuringDepth`), 20 items a collection
(`MaximumDestructuredCollectionCount`), 1,024 characters a string (`MaximumDestructuredStringLength`). They are set
before the `Serilog` section is read, so the section overrides any of them:

```json
"Serilog": { "Destructure": [ { "Name": "ToMaximumCollectionCount", "Args": { "maximumCollectionCount": 100 } } ] }
```

and so does `ConfigureLogging`; set an option to `null` to keep Serilog's own (depth 10, the rest unbounded).

## One logger per host

Every `ILogger` a host makes writes to that host's Serilog logger (Serilog's `AddSerilog` with
`preserveStaticLogger: true`), and the host's stop disposes that logger and nothing else. So two hosts in one process
(a test's, `WebApplicationFactory` side by side) each log as themselves, whenever their loggers are made, and one
stopping never closes the other's logger. (Before 4.4.1 each logger wrote through the static `Log.Logger` of the
moment it was made, which was the last host built, and a host's stop closed `Log.Logger`.)

Serilog's static `Log.Logger` is still set, for code logging through the static API (`Log.Information(...)`): to the
first host's logger while it runs, which in a service is the only host, as before. When that host stops, `Log.Logger`
goes back to `Logger.None` (what `Log.CloseAndFlush()` leaves), unless something else replaced it meanwhile, and the
next host built takes it. A test with several hosts should log through a host's `ILogger`, not the static API.

## Request logging

`app.UseServiceRequestLogging()` (`Resrcify.SharedKernel.Observability.Extensions`) replaces
`app.UseSerilogRequestLogging()`. `app.UseServiceDefaults()` adds it in its place, with the exception handler after
it ([above](#the-start-of-the-pipeline-useservicedefaults)); called by hand, place it **before `UseExceptionHandler()`**
(and before `UseRouting()`), once (a second call throws: it would log every request twice):

```csharp
app.UseServiceRequestLogging();
app.UseExceptionHandler();
```

There it logs the status the exception handler answered: a 500 for an unhandled exception (whose stack the handler logs,
once: Web's `ResultExceptionHandler` follows the logged-once convention, so after a mediator behavior has logged it,
only a `Debug` line), and a 499 for a request the client gave up on. Placed after `UseExceptionHandler()`, where
`UseSerilogRequestLogging()` usually went, Serilog's middleware sees the exception itself, and Serilog logs every
exception passing through it as "responded 500", at `Error`, a client abort (an `OperationCanceledException` once
`RequestAborted` is cancelled) included. It still logs correctly there, so a service that hasn't moved it isn't
misled: its own branch answers a client abort (an `OperationCanceledException` or `IOException` thrown once
`RequestAborted` is cancelled, as `UseExceptionHandler()` tells one) with a 499, logged at `Information` with no
exception, and the line of a real exception carries its stack only when nothing logged it before (the
`LoggedExceptions` convention, through Results' `LoggedExceptions.Claim`), so the stack is logged once either way.

One line per request, Serilog's `HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.0000} ms`:

| Request | Line |
|---|---|
| `UntracedPaths` (`/health`, `/health/ready`, `/health/live`, `/metrics` by default) | none |
| 5xx, or an exception (the exception handler then answers 500) | `Error` |
| a request the client gave up on (499) | `Information` |
| anything else, 4xx included | `Information` |

- **The probes and the scrape aren't logged at all**, rather than at `Verbose`: they come every few seconds and say
  nothing a metric doesn't. They are the paths the tracing leaves out, from the same list (`UntracedPaths`), so a path
  added there (a metrics endpoint mapped elsewhere) leaves both.
- **A 4xx is `Information`**: in these services a 4xx is a failed result answered as problem details (validation,
  not found, conflict, unauthorized), an expected answer rather than a fault of the service, and it would bury the
  real warnings. A service that wants them louder sets `GetLevel` (below).
- **Properties** (`RequestLogProperties`): `RequestHost` (the `Host` header), `ClientIp` (the connection's remote
  address, IPv4 written as IPv4; behind a proxy, the proxy's unless `UseForwardedHeaders()` runs first) and `UserId`
  (the `ClaimTypes.NameIdentifier` claim, the one Web's `GetUserId()` reads, when the request is authenticated; read
  when the request ends, so wherever `UseAuthentication()` is). Every line also carries `TraceId` and `SpanId`, those of
  the request's span, from `AddServiceTelemetry`'s enricher.
- It writes through the host's own Serilog logger, not the static `Log.Logger` (or the `Logger` `configure` sets),
  following the logged-once convention for an exception's stack.

It needs `AddServiceTelemetry` (for the paths) with Serilog as the logger (`Logging` on, or the service's own
`AddSerilog`); without them it throws `InvalidOperationException` saying which. `configure` runs on Serilog's
`RequestLoggingOptions` already holding these defaults: replace one, or chain onto the enrichment to add a field:

```csharp
app.UseServiceRequestLogging(logging =>
{
    logging.GetLevel = (context, _, exception) => exception is not null || context.Response.StatusCode >= 500
        ? LogEventLevel.Error
        : context.Response.StatusCode >= 400 ? LogEventLevel.Warning : LogEventLevel.Information;

    var enrich = logging.EnrichDiagnosticContext;
    logging.EnrichDiagnosticContext = (diagnostics, context) =>
    {
        enrich?.Invoke(diagnostics, context);
        diagnostics.Set("UserAgent", context.Request.Headers.UserAgent.ToString());
    };
});
```

## Turning parts off, adding more

| Option | Default | |
|---|---|---|
| `Tracing`, `Metrics`, `Logging` | on | The three parts. |
| `AspNetCoreInstrumentation`, `HttpClientInstrumentation`, `RuntimeInstrumentation` | on | The instrumentation libraries. |
| `SharedKernelInstrumentation` | on | `Resrcify.SharedKernel.*` and Rebus.Diagnostics. |
| `QuartzInstrumentation` | on | Quartz 4's source and meter. |
| `NpgsqlInstrumentation` | on | Npgsql's activity source (`TelemetrySources.Npgsql`); harmless without PostgreSQL. |
| `PrometheusExporter` | on | The exporter `MapServiceMetrics` serves. |
| `OtlpExporter` | on | Still needs `Observability:OtlpEndpoint`. |
| `UntracedPaths` | `/metrics`, `/health` | Request path prefixes left out of the traces and the request log (their metrics stay). |
| `ActivitySources`, `Meters` | empty | More names to subscribe to, e.g. `StackExchange.Redis`, or the `Npgsql` meter; wildcards allowed. |
| `MaximumDestructuringDepth`, `MaximumDestructuredCollectionCount`, `MaximumDestructuredStringLength` | 4, 20, 1024 | Serilog's destructuring bounds; the `Serilog` section and `ConfigureLogging` override them, `null` turns one off. |
| `ConfigureTracing`, `ConfigureMetrics`, `ConfigureLogging` | none | Run last on the tracer, the meter provider and the Serilog configuration. |

```csharp
services.AddServiceTelemetry("swgohapi", configuration, telemetry =>
{
    telemetry.QuartzInstrumentation = false;
    telemetry.ConfigureTracing = tracing => tracing.AddRedisInstrumentation();
});
```

## Moving a service to it: before and after

Before (Shard, every service has its own copy):

```csharp
// InfrastructureServiceRegistration
Serilog.Debugging.SelfLog.Enable(Console.Error);
services.AddSerilog(configure => configure.ReadFrom.Configuration(configuration));
services
    .AddOptions<ObservabilityOptions>()
    .BindConfiguration(ObservabilityOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();
var observability = configuration.GetSection(ObservabilityOptions.SectionName).Get<ObservabilityOptions>();
services
    .AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("shardmanagement"))
    .WithMetrics(metrics => metrics
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddRuntimeInstrumentation()
        .AddMeter(RebusDiagnosticConstants.MeterName)
        .AddMeter(MessageBusDiagnostics.MeterName)
        .AddMeter(OutboxDiagnostics.MeterName)
        .AddPrometheusExporter())
    .WithTracing(tracing =>
    {
        tracing
            .AddAspNetCoreInstrumentation()
            .AddHttpClientInstrumentation()
            .AddSource(QuartzInstrumentation.ActivitySourceName)
            .AddSource("Npgsql")
            .AddSource(OutboxDiagnostics.ActivitySourceName)
            .AddSource(RebusDiagnosticConstants.ActivitySourceName);
        if (!string.IsNullOrWhiteSpace(observability?.OtlpEndpoint))
            tracing.AddOtlpExporter(otlp => otlp.Endpoint = new Uri(observability.OtlpEndpoint));
    });

// Program.cs
app.UseSerilogRequestLogging();
// ...
app.MapPrometheusScrapingEndpoint().AllowAnonymous();
```

After:

```csharp
// InfrastructureServiceRegistration
services.AddServiceTelemetry("shardmanagement", configuration);

// Program.cs
app.UseServiceDefaults();   // the request logging, then UseExceptionHandler()
// ...
app.MapServiceMetrics();
```

Then delete the service's `ObservabilityOptions` class, and the package references this package brings (the
OpenTelemetry host, instrumentation and OTLP exporter packages, `Serilog.Extensions.Hosting`,
`Serilog.Settings.Configuration`, `Serilog.AspNetCore`); keep the Serilog sinks and the Prometheus exporter. The configuration doesn't change. What the service gains: the mediator's spans and metrics and the Quartz meter (which
most services didn't subscribe to), trace ids on every log line, no spans and no request lines for the probes and the
scrape, and the host, client IP and user id on every request line.

## Related modules

- `Resrcify.SharedKernel.Web`: `MapHealthEndpoints()` for the `/health`, `/health/ready` and `/health/live` probes,
  and `AddResultProblemDetails()`, the problem details `UseServiceDefaults()`'s exception handler answers with.
- `Resrcify.SharedKernel.Mediator`, `Resrcify.SharedKernel.UnitOfWork`, `Resrcify.SharedKernel.MessageBus`: the
  sources and meters this package subscribes to (their `*Diagnostics` classes describe what each records).
