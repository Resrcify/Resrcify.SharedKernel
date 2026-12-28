using Microsoft.AspNetCore.Authorization;

namespace Resrcify.SharedKernel.Web.Authorization;

/// <summary>
/// The endpoint says who may call it. Part of the fallback policy, which ASP.NET Core applies to an endpoint that says
/// nothing: so nobody ever meets it.
/// </summary>
internal sealed class StatedAccessRequirement
    : IAuthorizationRequirement
{
    /// <inheritdoc />
    public override string ToString()
        => $"{nameof(StatedAccessRequirement)}: the endpoint must say who may call it (RequirePermission or AllowAnonymous)";
}
