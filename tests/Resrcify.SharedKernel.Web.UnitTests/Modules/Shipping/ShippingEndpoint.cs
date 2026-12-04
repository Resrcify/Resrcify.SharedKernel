using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Resrcify.SharedKernel.Web.Abstractions;

namespace Resrcify.SharedKernel.Web.UnitTests.Modules.Shipping;

/// <summary>An endpoint of a module the test apps don't list.</summary>
internal sealed class ShippingEndpoint
    : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
        => app.MapGet("/modules/shipping", () => "ok");
}
