using Microsoft.EntityFrameworkCore;

namespace Resrcify.SharedKernel.UnitOfWork.Postgres.UnitTests.Modules.Billing;

/// <summary>The Billing test module's context.</summary>
internal sealed class BillingDbContext(DbContextOptions<BillingDbContext> options)
    : DbContext(options);
