using System;
using Microsoft.EntityFrameworkCore;
using Resrcify.SharedKernel.UnitOfWork.Extensions;

namespace Resrcify.SharedKernel.UnitOfWork.Postgres.UnitTests.Modules.Orders;

/// <summary>The Orders test module's context: its orders and its outbox, in no schema of its own.</summary>
internal sealed class OrdersDbContext(DbContextOptions<OrdersDbContext> options)
    : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyOutboxMessageConfiguration();
        modelBuilder.Entity<PlacedOrder>(order => order.HasKey(x => x.Id));
    }
}

/// <summary>A context that names its own default schema.</summary>
internal sealed class OwnSchemaDbContext(DbContextOptions<OwnSchemaDbContext> options)
    : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("own");
        modelBuilder.Entity<PlacedOrder>(order => order.HasKey(x => x.Id));
    }
}

internal sealed class PlacedOrder
{
    public Guid Id { get; set; }
}
