using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Resrcify.SharedKernel.Web.Abstractions;

namespace Resrcify.SharedKernel.Web.UnitTests.Modules.Billing.Invoices;

/// <summary>
/// An endpoint below the Billing namespace: Billing's own without another module, the Invoices module's when it lists
/// this namespace (the longer prefix).
/// </summary>
internal sealed class InvoicesEndpoint
    : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
        => app.MapGet("/modules/billing/invoices", () => "ok");
}
