using Resrcify.SharedKernel.Abstractions.Modules;
using Resrcify.SharedKernel.Observability.Configuration;

namespace Resrcify.SharedKernel.Observability.Modules;

/// <summary>
/// A module with a part in the app's telemetry: a meter or tracing source of its own, a log filter, an instrumentation
/// (e.g. Redis spans when its cache is Redis). <c>AddServiceTelemetry</c>, in an app hosting modules, asks each listed
/// module that is one, in the app's order, after the app's own <c>configure</c>.
/// </summary>
/// <remarks>
/// The modules are read from the service collection when <c>AddServiceTelemetry</c> runs: register them first
/// (<c>builder.AddModules(...)</c>, then <c>AddServiceTelemetry</c>). A module that isn't listed adds nothing.
/// </remarks>
/// <example>
/// <code>
/// internal sealed class SupplierHealthModule : IWebAppModule, ITelemetryModule
/// {
///     public void ConfigureTelemetry(ServiceTelemetryOptions telemetry)
///         =&gt; telemetry.Meters.Add(SupplierHealthMetrics.MeterName);
///     ...
/// }
/// </code>
/// </example>
public interface ITelemetryModule
    : IAppModule
{
    /// <summary>Adds the module's part to the app's telemetry options.</summary>
    void ConfigureTelemetry(ServiceTelemetryOptions telemetry);
}
