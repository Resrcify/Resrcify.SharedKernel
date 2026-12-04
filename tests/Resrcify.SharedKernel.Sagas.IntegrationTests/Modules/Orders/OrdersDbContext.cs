using System;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Resrcify.SharedKernel.DomainDrivenDesign.Primitives;
using Resrcify.SharedKernel.Sagas.Data;
using Resrcify.SharedKernel.Sagas.Extensions;
using Resrcify.SharedKernel.UnitOfWork.Extensions;

namespace Resrcify.SharedKernel.Sagas.IntegrationTests.Modules.Orders;

/// <summary>An order, raising <see cref="OrderPlaced"/> when placed.</summary>
internal sealed class ShopOrder
    : AggregateRoot<Guid>
{
    private ShopOrder(Guid id, decimal total)
        : base(id)
        => Total = total;

    public decimal Total { get; private set; }

    public static ShopOrder Place(Guid id, decimal total)
    {
        var order = new ShopOrder(id, total);
        order.RaiseDomainEvent(new OrderPlaced(Guid.NewGuid(), id, total));
        return order;
    }
}

internal sealed record OrderPlaced(Guid Id, Guid OrderId, decimal Total)
    : DomainEvent(Id);

/// <summary>The Orders module's database: its orders, its outbox and its sagas, in its schema (no schema named here).</summary>
internal sealed class OrdersDbContext(DbContextOptions<OrdersDbContext> options)
    : DbContext(options)
{
    public DbSet<ShopOrder> Orders => Set<ShopOrder>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ShopOrder>(order =>
        {
            order.ToTable("ShopOrders");
            order.HasKey(entry => entry.Id);
            order.Property(entry => entry.Id).ValueGeneratedNever();
            order.Property(entry => entry.Total).HasPrecision(18, 2);
        });
        modelBuilder.ApplyOutboxMessageConfiguration();
        modelBuilder.ApplySagaConfiguration();
        modelBuilder.ApplyConfiguration(new FulfilmentConfiguration());
    }
}

/// <summary>The fulfilment saga's data, a table of the Orders module.</summary>
internal sealed class FulfilmentConfiguration
    : SagaDataConfiguration<Fulfilment, FulfilmentState>
{
    protected override void ConfigureData(EntityTypeBuilder<Fulfilment> data)
        => data.ToTable("Fulfilments");
}
