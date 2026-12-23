using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Authorization;

namespace Resrcify.SharedKernel.Web.Authorization;

/// <summary>
/// The caller needs any one of <see cref="Permissions"/>: what <c>RequirePermission(...)</c> asks for, also usable in a
/// policy of the service's own. The caller's login meets it (<see cref="EndpointPermissionOptions.ClaimTypes"/>); a
/// service lets more callers meet it with a handler of its own, as for any requirement.
/// </summary>
/// <example>
/// <code>
/// // Administrators may do everything.
/// internal sealed class AdministratorsHandler : AuthorizationHandler&lt;PermissionRequirement&gt;
/// {
///     protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
///     {
///         if (context.User.IsInRole("administrator"))
///             context.Succeed(requirement);
///         return Task.CompletedTask;
///     }
/// }
///
/// services.AddSingleton&lt;IAuthorizationHandler, AdministratorsHandler&gt;();
/// </code>
/// </example>
public sealed class PermissionRequirement
    : IAuthorizationRequirement
{
    /// <summary>Needs any one of <paramref name="permissions"/>.</summary>
    /// <exception cref="ArgumentException">No permission is named, or one is blank.</exception>
    public PermissionRequirement(params string[] permissions)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        if (permissions.Length == 0 || permissions.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("A permission has a name: name at least one, and none blank.", nameof(permissions));

        Permissions = [.. permissions];
    }

    /// <summary>The permissions of which the caller needs one.</summary>
    public IReadOnlyList<string> Permissions { get; }

    /// <inheritdoc />
    public override string ToString()
        => $"{nameof(PermissionRequirement)}: the caller needs {string.Join(" or ", Permissions)}";
}
