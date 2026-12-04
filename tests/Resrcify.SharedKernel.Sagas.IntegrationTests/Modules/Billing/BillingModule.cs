using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Abstractions.MessageBus;
using Resrcify.SharedKernel.Abstractions.UnitOfWork;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Sagas.IntegrationTests.Modules.Orders.Contracts;
using Resrcify.SharedKernel.UnitOfWork.Extensions;
using Resrcify.SharedKernel.UnitOfWork.Postgres.Extensions;
using Resrcify.SharedKernel.Web.Modules;

namespace Resrcify.SharedKernel.Sagas.IntegrationTests.Modules.Billing;

internal sealed class Invoice
{
    public Guid Id { get; set; }

    public Guid OrderId { get; set; }

    public decimal Amount { get; set; }
}

/// <summary>The Billing module's database, in the <c>billing</c> schema.</summary>
internal sealed class BillingDbContext(DbContextOptions<BillingDbContext> options)
    : DbContext(options)
{
    public DbSet<Invoice> Invoices => Set<Invoice>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Invoice>(invoice =>
        {
            invoice.HasKey(entry => entry.Id);
            invoice.Property(entry => entry.Amount).HasPrecision(18, 2);
        });
        modelBuilder.ApplyOutboxMessageConfiguration();
    }
}

/// <summary>Bills a manual invoice: saved by the Billing module's unit of work.</summary>
internal sealed record CreateInvoiceCommand(Guid OrderId, decimal Amount)
    : ICommand;

internal sealed class CreateInvoiceCommandHandler(BillingDbContext context)
    : ICommandHandler<CreateInvoiceCommand>
{
    public Task<Result> Handle(
        CreateInvoiceCommand request,
        CancellationToken cancellationToken)
    {
        context.Invoices.Add(new Invoice { Id = Guid.NewGuid(), OrderId = request.OrderId, Amount = request.Amount });
        return Task.FromResult(Result.Success());
    }
}

/// <summary>The Billing module's consumer of the Orders module's contract: bills each placed order.</summary>
internal sealed class InvoicePlacedOrderHandler(
    BillingDbContext context,
    [FromKeyedServices("Billing")] IUnitOfWork unitOfWork)
    : IIntegrationEventHandler<OrderPlacedIntegrationEvent>
{
    public async Task<Result> HandleAsync(
        OrderPlacedIntegrationEvent integrationEvent,
        CancellationToken cancellationToken)
    {
        context.Invoices.Add(new Invoice { Id = Guid.NewGuid(), OrderId = integrationEvent.OrderId, Amount = integrationEvent.Total });
        await unitOfWork.CompleteAsync(cancellationToken);
        return Result.Success();
    }
}

/// <summary>The Billing module: its database in the <c>billing</c> schema and its consumer.</summary>
internal sealed class BillingModule
    : IWebAppModule
{
    public string Name => "Billing";

    public IReadOnlyList<string> Namespaces { get; } = [typeof(BillingModule).Namespace!];

    public void Register(IHostApplicationBuilder builder)
        => builder.AddModuleDatabase<BillingDbContext>("billing", configureOutbox: ModuleTestHost.PollRarely);

    public void Map(IEndpointRouteBuilder endpoints)
    {
        // No endpoints.
    }
}
