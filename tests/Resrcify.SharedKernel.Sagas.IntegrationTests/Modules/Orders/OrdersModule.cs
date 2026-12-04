using System.Collections.Generic;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;
using Resrcify.SharedKernel.UnitOfWork.Postgres.Extensions;
using Resrcify.SharedKernel.Web.Modules;

namespace Resrcify.SharedKernel.Sagas.IntegrationTests.Modules.Orders;

/// <summary>The Orders module: its database in the <c>orders</c> schema, its commands, its saga.</summary>
internal sealed class OrdersModule
    : IWebAppModule
{
    public string Name => "Orders";

    public IReadOnlyList<string> Namespaces { get; } = [typeof(OrdersModule).Namespace!];

    public void Register(IHostApplicationBuilder builder)
        => builder.AddModuleDatabase<OrdersDbContext>("orders", configureOutbox: ModuleTestHost.PollRarely);

    public void Map(IEndpointRouteBuilder endpoints)
    {
        // No endpoints.
    }
}
