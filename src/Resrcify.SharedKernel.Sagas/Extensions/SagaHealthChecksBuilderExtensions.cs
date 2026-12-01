using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Resrcify.SharedKernel.Abstractions.Health;
using Resrcify.SharedKernel.Sagas.Diagnostics;

namespace Resrcify.SharedKernel.Sagas.Extensions;

/// <summary>The sagas' health check.</summary>
public static class SagaHealthChecksBuilderExtensions
{
    /// <summary>
    /// Fails while a saga of <typeparamref name="TDbContext"/> that isn't finished has handled nothing for its
    /// <c>StuckAfter</c> (or the sagas couldn't be counted for three monitor intervals): as
    /// <see cref="HealthStatus.Degraded"/> unless <paramref name="failureStatus"/> says otherwise, so it alerts without
    /// taking the service out (<c>/health/ready</c> answers 200 for Degraded). Needs <c>AddSagas&lt;TDbContext&gt;</c>.
    /// </summary>
    /// <param name="tags">The check's tags: <see cref="HealthTags.Ready"/> when <see langword="null"/>; <c>[]</c> for none.</param>
    public static IHealthChecksBuilder AddSagas<TDbContext>(
        this IHealthChecksBuilder builder,
        string? name = null,
        HealthStatus? failureStatus = null,
        IEnumerable<string>? tags = null)
        where TDbContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.Add(new HealthCheckRegistration(
            name ?? $"sagas-{typeof(TDbContext).Name}",
            provider => ActivatorUtilities.CreateInstance<SagaHealthCheck<TDbContext>>(provider),
            failureStatus ?? HealthStatus.Degraded,
            tags ?? [HealthTags.Ready]));
    }
}
