using System;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Resrcify.SharedKernel.Abstractions.Sagas;
using Resrcify.SharedKernel.Sagas.Storage;

namespace Resrcify.SharedKernel.Sagas.Data;

/// <summary>Where a saga's data row says whose it is.</summary>
public static class SagaDataConfiguration
{
    /// <summary>The data row's key, a shadow property: the saga's id (<c>SagaInstances.Id</c>).</summary>
    public const string SagaIdProperty = "SagaId";
}

/// <summary>
/// Maps a saga's data (a domain aggregate, or plain saga data) to a table of the service's DbContext: one row per saga,
/// keyed by the saga's id (a shadow <c>SagaId</c>, so a domain aggregate keeps its own <c>Id</c>, a column of its own)
/// and deleted with it, its own properties as columns. The saga's state, revision and timeouts are kept in the saga
/// tables (<c>SagaInstances</c>, <c>SagaTimeouts</c>), so the state isn't mapped here. The service's migrations change
/// the table as the data changes: a renamed property is a <c>RenameColumn</c> (EF scaffolds a drop and an add, which
/// loses the values: edit it), a removed one a <c>DropColumn</c>, a new one a column with a default that suits the
/// sagas stored without it.
/// </summary>
/// <example>
/// <code>
/// internal sealed class EventSyncConfiguration : SagaDataConfiguration&lt;EventSync, EventSyncState&gt;
/// {
///     protected override void ConfigureData(EntityTypeBuilder&lt;EventSync&gt; data)
///     {
///         data.ToTable("EventSyncs");
///         data.Property(sync =&gt; sync.EventCode).HasMaxLength(50);
///     }
/// }
/// </code>
/// Applied as any configuration (<c>modelBuilder.ApplyConfigurationsFromAssembly</c>); the host doesn't start while a
/// registered saga's data isn't mapped.
/// </example>
/// <typeparam name="TData">The saga's data.</typeparam>
/// <typeparam name="TState">The saga's states.</typeparam>
public abstract class SagaDataConfiguration<TData, TState>
    : IEntityTypeConfiguration<TData>
    where TData : class, ISagaData<TState>
    where TState : struct, Enum
{
    public void Configure(EntityTypeBuilder<TData> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Property<Guid>(SagaDataConfiguration.SagaIdProperty).ValueGeneratedNever();
        builder.HasKey(SagaDataConfiguration.SagaIdProperty);
        builder.Ignore(data => data.State);
        builder.HasOne<SagaInstance>()
            .WithOne()
            .HasForeignKey<TData>(SagaDataConfiguration.SagaIdProperty)
            .OnDelete(DeleteBehavior.Cascade);
        ConfigureData(builder);
    }

    /// <summary>The table's name and the saga's own columns (their lengths, indexes, owned collections).</summary>
    protected abstract void ConfigureData(EntityTypeBuilder<TData> data);
}
