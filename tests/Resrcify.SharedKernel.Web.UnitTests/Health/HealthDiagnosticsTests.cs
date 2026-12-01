using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Resrcify.SharedKernel.Web.Health;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Web.UnitTests.Health;

public sealed class HealthDiagnosticsTests
{
    [Fact]
    public async Task AHealthAnswer_Should_SetEachChecksStatusGauge()
    {
        // Check names of this test only: the gauge is process-wide.
        using var collector = new MetricCollector<int>(null, HealthDiagnostics.MeterName, "health.check.status");

        await HealthResponseWriter.WriteAsync(new DefaultHttpContext(), Report(
            ("diag-healthy", HealthStatus.Healthy),
            ("diag-degraded", HealthStatus.Degraded),
            ("diag-unhealthy", HealthStatus.Unhealthy)));
        collector.RecordObservableInstruments();

        var last = collector.GetMeasurementSnapshot()
            .GroupBy(measurement => (string)measurement.Tags["check"]!)
            .ToDictionary(group => group.Key, group => group.Last().Value);
        last["diag-healthy"].ShouldBe(0);
        last["diag-degraded"].ShouldBe(1);
        last["diag-unhealthy"].ShouldBe(2);
    }

    [Fact]
    public async Task ALaterAnswer_Should_ReplaceACheckLastStatus()
    {
        using var collector = new MetricCollector<int>(null, HealthDiagnostics.MeterName, "health.check.status");

        await HealthResponseWriter.WriteAsync(new DefaultHttpContext(), Report(("diag-recovers", HealthStatus.Degraded)));
        await HealthResponseWriter.WriteAsync(new DefaultHttpContext(), Report(("diag-recovers", HealthStatus.Healthy)));
        collector.RecordObservableInstruments();

        collector.GetMeasurementSnapshot()
            .Last(measurement => (string?)measurement.Tags["check"] == "diag-recovers")
            .Value.ShouldBe(0);
    }

    private static HealthReport Report(params (string Name, HealthStatus Status)[] checks)
        => new(
            checks.ToDictionary(
                check => check.Name,
                check => new HealthReportEntry(check.Status, null, TimeSpan.Zero, null, null)),
            TimeSpan.Zero);
}
