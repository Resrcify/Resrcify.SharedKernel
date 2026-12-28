using System;
using Microsoft.AspNetCore.Builder;
using Resrcify.SharedKernel.Web.Authorization;

namespace Resrcify.SharedKernel.Web.Extensions;

/// <summary>
/// Says which permission a mapped endpoint needs. An endpoint anybody may call says so with ASP.NET Core's own
/// <c>AllowAnonymous()</c>.
/// </summary>
public static class EndpointPermissionConventionBuilderExtensions
{
    /// <summary>
    /// The endpoint (or each endpoint of the group) needs a permission: any one of <paramref name="permissions"/>, as
    /// with <c>RequireRole</c>. Called twice, on the endpoint or on its group, it needs both. Controllers say it with
    /// <see cref="RequirePermissionAttribute"/>.
    /// </summary>
    /// <param name="builder">The endpoint or the group.</param>
    /// <param name="permissions">The permissions, as the sign-in service writes them; case matters.</param>
    /// <returns><paramref name="builder"/>.</returns>
    /// <exception cref="ArgumentException">No permission is named, or one is blank.</exception>
    /// <example>
    /// <code>
    /// app.MapGet("/orders/{id}", GetOrder).RequirePermission("orders.read");
    /// app.MapGet("/opening-hours", GetOpeningHours).AllowAnonymous();
    /// </code>
    /// </example>
    public static TBuilder RequirePermission<TBuilder>(
        this TBuilder builder,
        params string[] permissions)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        var needed = new RequirePermissionAttribute(permissions);
        builder.Add(endpoint => endpoint.Metadata.Add(needed));
        return builder;
    }
}
