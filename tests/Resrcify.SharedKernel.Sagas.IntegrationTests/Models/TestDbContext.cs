using System;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Resrcify.SharedKernel.Sagas.Data;
using Resrcify.SharedKernel.Sagas.Extensions;
using Resrcify.SharedKernel.Sagas.Storage;
using Resrcify.SharedKernel.UnitOfWork.Extensions;
using Resrcify.SharedKernel.UnitOfWork.Outbox;

namespace Resrcify.SharedKernel.Sagas.IntegrationTests.Models;

internal sealed class Shipment
{
    public Guid Id { get; set; }

    public Guid OrderId { get; set; }
}

internal sealed class StockReading
{
    public Guid Id { get; set; }

    public Guid SagaId { get; set; }

    public string Sku { get; set; } = string.Empty;

    public int? Level { get; set; }

    public string? Error { get; set; }

    public bool Late { get; set; }
}

/// <summary>A service's DbContext: its own tables, the outbox's and the sagas'.</summary>
internal sealed class TestDbContext(DbContextOptions<TestDbContext> options)
    : DbContext(options)
{
    public DbSet<Shipment> Shipments => Set<Shipment>();

    public DbSet<StockReading> StockReadings => Set<StockReading>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public DbSet<SagaInstance> Sagas => Set<SagaInstance>();

    /// <summary>The order saga's data: its own table (<see cref="OrderDataConfiguration"/>).</summary>
    public DbSet<OrderData> Orders => Set<OrderData>();

    /// <summary>The parcel saga's data: a domain aggregate (a DDD service's).</summary>
    public DbSet<Parcel> Parcels => Set<Parcel>();

    public DbSet<SagaTimeout> Timeouts => Set<SagaTimeout>();

    public DbSet<SagaCorrelation> Correlations => Set<SagaCorrelation>();

    public DbSet<SagaTransition> Transitions => Set<SagaTransition>();

    public DbSet<SagaRequest> Requests => Set<SagaRequest>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Shipment>(shipment => shipment.HasKey(entry => entry.Id));
        modelBuilder.Entity<StockReading>(reading => reading.HasKey(entry => entry.Id));
        modelBuilder.ApplyOutboxMessageConfiguration();
        modelBuilder.ApplySagaConfiguration();
        modelBuilder.ApplyConfiguration(new OrderDataConfiguration());
        modelBuilder.ApplyConfiguration(new ParcelConfiguration());
    }
}

/// <summary>The order saga's data as the service maps it: its own table, its own columns.</summary>
internal sealed class OrderDataConfiguration : SagaDataConfiguration<OrderData, OrderState>
{
    protected override void ConfigureData(EntityTypeBuilder<OrderData> data)
    {
        data.ToTable("Orders");
        data.Property(order => order.Paid).HasPrecision(18, 2);
    }
}
