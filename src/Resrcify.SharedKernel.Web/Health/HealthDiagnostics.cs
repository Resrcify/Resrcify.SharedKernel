using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.Metrics;
using System.Linq;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Resrcify.SharedKernel.Web.Health;

/// <summary>
/// The health checks' last status as a metric, for alerts on a Degraded service (the probes see only Unhealthy: a 503).
/// <c>health.check.status</c>, tagged <c>check</c>: 0 Healthy, 1 Degraded, 2 Unhealthy, as the health endpoints
/// (<see cref="HealthResponseWriter"/>) last answered it. The readiness probe keeps the ready checks current; a check
/// only <c>/health</c> runs is as current as its last call. The service's telemetry (<c>AddServiceTelemetry</c>)
/// subscribes to <see cref="MeterName"/> by its <c>Resrcify.SharedKernel.*</c> prefix.
/// </summary>
public static class HealthDiagnostics
{
    public const string MeterName = "Resrcify.SharedKernel.Web.Health";

    private static readonly Meter Meter = new(MeterName);

    private static readonly ConcurrentDictionary<string, int> LastStatus = new(System.StringComparer.Ordinal);

    private static readonly ObservableGauge<int> Status = Meter.CreateObservableGauge(
        "health.check.status",
        () => LastStatus.Select(entry => new Measurement<int>(
            entry.Value,
            new KeyValuePair<string, object?>("check", entry.Key))),
        description: "Each health check's last status: 0 Healthy, 1 Degraded, 2 Unhealthy.");

    /// <summary>Notes the status of every check in <paramref name="report"/>.</summary>
    internal static void Record(HealthReport report)
    {
        // The gauge reports what was noted here; reading it makes sure it exists before the first report.
        _ = Status;
        foreach (var (check, entry) in report.Entries)
            LastStatus[check] = ValueOf(entry.Status);
    }

    internal static int ValueOf(HealthStatus status)
        => status switch
        {
            HealthStatus.Healthy => 0,
            HealthStatus.Degraded => 1,
            _ => 2,
        };
}
