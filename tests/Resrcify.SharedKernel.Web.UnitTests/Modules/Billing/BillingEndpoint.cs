using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Resrcify.SharedKernel.Web.Abstractions;

namespace Resrcify.SharedKernel.Web.UnitTests.Modules.Billing;

/// <summary>An endpoint the Billing test module owns.</summary>
internal sealed class BillingEndpoint
    : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
        => app.MapGet("/modules/billing", () => "ok");
}
