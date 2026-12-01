using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Resrcify.SharedKernel.Sagas.Diagnostics;

/// <summary>
/// Fails (as its registration's failure status, Degraded by default) while a saga that isn't finished has handled
/// nothing for its <c>StuckAfter</c>, or while the monitor hasn't completed a round (counted the sagas and sent their lost
/// timeouts again) for three of its intervals. Reads the monitor's last count: a probe costs no query.
/// </summary>
internal sealed class SagaHealthCheck<TDbContext>(
    SagaMonitor<TDbContext> monitor,
    SagaOptions options,
    TimeProvider time)
    : IHealthCheck
    where TDbContext : DbContext
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var census = monitor.Census;
        var failure = context.Registration.FailureStatus;
        if (census is null)
            return Task.FromResult(HealthCheckResult.Healthy("The sagas haven't been counted yet."));

        var age = time.GetUtcNow().UtcDateTime - census.MeasuredOnUtc;
        if (age > options.MonitorInterval * 3)
            return Task.FromResult(new HealthCheckResult(
                failure,
                string.Create(CultureInfo.InvariantCulture, $"The sagas were last counted {age.TotalMinutes:0} minutes ago.")));

        var stuck = census.Stuck.Where(entry => entry.Count > 0).ToList();
        var data = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var entry in census.Stuck)
            data[entry.Saga] = entry.Count;
        if (stuck.Count == 0)
            return Task.FromResult(HealthCheckResult.Healthy("No saga is stuck.", data));

        var description = string.Join(", ", stuck.Select(entry => string.Create(CultureInfo.InvariantCulture, $"{entry.Count} {entry.Saga}")));
        return Task.FromResult(new HealthCheckResult(failure, $"Stuck sagas (nothing handled for their StuckAfter): {description}.", data: data));
    }
}
