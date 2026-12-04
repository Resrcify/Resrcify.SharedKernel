using Microsoft.EntityFrameworkCore;

namespace Resrcify.SharedKernel.Sagas.UnitTests.Fixtures;

/// <summary>The context of the module that owns the order saga, in the module tests.</summary>
internal sealed class OrdersModuleDb(DbContextOptions<OrdersModuleDb> options)
    : DbContext(options);
