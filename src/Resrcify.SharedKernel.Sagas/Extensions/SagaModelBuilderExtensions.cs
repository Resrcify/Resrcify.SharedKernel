using Microsoft.EntityFrameworkCore;
using Resrcify.SharedKernel.Sagas.Storage;

namespace Resrcify.SharedKernel.Sagas.Extensions;

/// <summary>The saga tables in a service's DbContext, as <c>ApplyOutboxMessageConfiguration</c> adds the outbox's.</summary>
public static class SagaModelBuilderExtensions
{
    /// <summary>
    /// Maps the saga tables (<c>SagaInstances</c>, <c>SagaCorrelations</c>, <c>SagaTransitions</c>, <c>SagaRequests</c>)
    /// in <paramref name="schema"/> (the provider's default when <see langword="null"/>). Call it from
    /// <c>OnModelCreating</c> and add a migration.
    /// </summary>
    public static ModelBuilder ApplySagaConfiguration(
        this ModelBuilder modelBuilder,
        string? schema = null)
    {
        System.ArgumentNullException.ThrowIfNull(modelBuilder);
        SagaModelConfiguration.Apply(modelBuilder, schema);
        return modelBuilder;
    }
}
