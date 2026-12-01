using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Resrcify.SharedKernel.Sagas.Runtime;
using Resrcify.SharedKernel.Sagas.Storage;

namespace Resrcify.SharedKernel.Sagas.Extensions;

/// <summary>
/// Fails the host's start when the sagas' storage doesn't fit the code: a registered saga whose data isn't mapped in
/// <typeparamref name="TDbContext"/> (<c>SagaDataConfiguration&lt;TData&gt;</c>), or a saga that isn't finished stored in a
/// state its state machine no longer has (renamed or removed without a migration moving the sagas in it): every message
/// of such a saga would fail to load it. A deploy that would strand running sagas stops at its first instance, before
/// any message fails; it starts once a migration moves them (<c>UPDATE "SagaInstances" SET "State" = …</c>) or they are
/// stopped first. Runs after the migrations (they run as the host starts, before this).
/// </summary>
internal sealed class SagaStoredStatesCheck<TDbContext>(
    IServiceProvider provider,
    SagaTypeRegistry registry)
    : IHostedService
    where TDbContext : DbContext
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TDbContext>();

        var unmapped = registry.All
            .Where(saga => !IsMappedBySagaId(context.Model.FindEntityType(saga.DataType)))
            .Select(saga => $"{saga.Name}'s {saga.DataType.Name}")
            .ToList();
        if (unmapped.Count > 0)
            throw new InvalidOperationException(
                $"A saga's data isn't mapped in {typeof(TDbContext).Name}: {string.Join(", ", unmapped)}. Map each with a " +
                "SagaDataConfiguration<TData, TState> (its own table keyed by the saga's id, changed by the service's migrations).");

        var stored = await context.Set<SagaInstance>()
            .Where(saga => !saga.IsFinished)
            .GroupBy(saga => new { saga.SagaType, saga.State })
            .Select(group => new { group.Key.SagaType, group.Key.State, Count = group.Count() })
            .ToListAsync(cancellationToken);

        var problems = new List<string>();
        foreach (var group in stored)
        {
            if (registry.Named(group.SagaType) is not { } saga || SagaRows.IsKnownState(saga.StateType, group.State))
                continue;
            problems.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{group.Count} {saga.Name} saga(s) in '{group.State}', which {saga.StateType.Name} no longer has"));
        }

        if (problems.Count > 0)
            throw new InvalidOperationException(
                "Running sagas are stored in states their state machine no longer has, so none of their messages could load " +
                "them: " + string.Join("; ", problems) + ". Move them with a migration (UPDATE \"SagaInstances\" SET " +
                "\"State\" = '<the state it became>' WHERE \"SagaType\" = '<saga>' AND \"State\" = '<the old one>'), or stop " +
                "those sagas first.");
    }

    public Task StopAsync(CancellationToken cancellationToken)
        => Task.CompletedTask;

    // Mapped, and keyed by the saga's id as SagaDataConfiguration maps it.
    private static bool IsMappedBySagaId(Microsoft.EntityFrameworkCore.Metadata.IEntityType? data)
        => data?.FindPrimaryKey() is { Properties: [{ Name: Data.SagaDataConfiguration.SagaIdProperty }] };
}
