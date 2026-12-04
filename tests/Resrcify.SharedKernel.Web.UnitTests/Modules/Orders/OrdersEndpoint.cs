using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Resrcify.SharedKernel.Web.Abstractions;

namespace Resrcify.SharedKernel.Web.UnitTests.Modules.Orders;

/// <summary>An endpoint the Orders test module owns.</summary>
internal sealed class OrdersEndpoint
    : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
        => app.MapGet("/modules/orders", () => "ok");
}
