using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Authorization;
using Resrcify.SharedKernel.Web.Extensions;

namespace Resrcify.SharedKernel.Web.Authorization;

/// <summary>
/// The endpoint needs a permission: on a controller, an action or a minimal API's handler; <c>RequirePermission(...)</c>
/// (<see cref="EndpointPermissionConventionBuilderExtensions"/>) says the same on a mapped endpoint or group. Of several
/// permissions in one attribute any one is enough, as with <c>[Authorize(Roles = "a,b")]</c>; two attributes need both.
/// The caller must be signed in, and the service's default authorization policy holds as with <c>[Authorize]</c>.
/// </summary>
/// <remarks>
/// It is metadata for ASP.NET Core's own authorization, which <c>services.AddEndpointPermissions(...)</c> teaches where a
/// permission is read from. Without that call the endpoint answers with an error, never with its content.
/// <c>AllowAnonymous</c> on the same endpoint opens it all the same, as it does with <c>[Authorize]</c>.
/// </remarks>
/// <example>
/// <code>
/// [RequirePermission("orders.read")]
/// public sealed class OrdersController : ApiController
/// {
///     [HttpPost]
///     [RequirePermission("orders.write")]              // both: orders.read and orders.write
///     public Task&lt;IResult&gt; Place(PlaceOrderRequest request) =&gt; ...
/// }
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class RequirePermissionAttribute
    : Attribute,
      IAuthorizeData,
      IAuthorizationRequirementData
{
    private readonly PermissionRequirement _requirement;

    /// <summary>Needs any one of <paramref name="permissions"/>.</summary>
    /// <exception cref="ArgumentException">No permission is named, or one is blank.</exception>
    public RequirePermissionAttribute(params string[] permissions)
        => _requirement = new PermissionRequirement(permissions);

    /// <summary>The permissions of which the caller needs one.</summary>
    public IReadOnlyList<string> Permissions
        => _requirement.Permissions;

    /// <summary>The comma-separated authentication schemes that may sign the caller in; the default policy's unless set.</summary>
    public string? AuthenticationSchemes { get; set; }

    string? IAuthorizeData.Policy
    {
        get => EndpointPermissionPolicies.SignedIn;
        set => throw new NotSupportedException("[RequirePermission] takes no policy: add [Authorize(Policy = ...)] beside it.");
    }

    string? IAuthorizeData.Roles
    {
        get => null;
        set => throw new NotSupportedException("[RequirePermission] takes no roles: add [Authorize(Roles = ...)] beside it.");
    }

    /// <summary>The requirement ASP.NET Core's authorization checks for this endpoint.</summary>
    public IEnumerable<IAuthorizationRequirement> GetRequirements()
        => [_requirement];

    /// <inheritdoc />
    public override string ToString()
        => $"RequirePermission({string.Join(" | ", Permissions)})";
}
