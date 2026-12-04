using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;
using Resrcify.SharedKernel.Abstractions.Modules;

namespace Resrcify.SharedKernel.Web.Modules;

/// <summary>
/// A module of a web app (<see cref="IAppModule"/>) with its two hooks: its registration and its endpoints. The host adds
/// its modules with <see cref="AppModuleExtensions.AddModules"/> and maps them with
/// <see cref="AppModuleExtensions.MapModules"/>, both in the list's order.
/// </summary>
/// <example>
/// <code>
/// internal sealed class OrdersModule : IWebAppModule
/// {
///     public string Name =&gt; "Orders";
///     public IReadOnlyList&lt;string&gt; Namespaces { get; } = ["Shop.Orders"];
///
///     public void Register(IHostApplicationBuilder builder)
///         =&gt; builder.Services.AddOrders(builder.Configuration);
///
///     public void Map(IEndpointRouteBuilder endpoints)
///         =&gt; endpoints.MapOrders();
/// }
/// </code>
/// </example>
public interface IWebAppModule
    : IAppModule
{
    /// <summary>
    /// Registers the module's services: each layer's registration, its validated options (bound from
    /// <c>builder.Configuration</c>; services take <c>IOptions&lt;T&gt;</c>, never <c>IConfiguration</c>), its health
    /// checks, its database. The modules registered before it are in <c>builder.Services</c> already.
    /// </summary>
    void Register(IHostApplicationBuilder builder);

    /// <summary>Maps the module's endpoints (none for a module without any).</summary>
    void Map(IEndpointRouteBuilder endpoints);
}
