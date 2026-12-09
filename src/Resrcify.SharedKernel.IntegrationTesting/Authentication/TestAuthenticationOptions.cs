using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;

namespace Resrcify.SharedKernel.IntegrationTesting.Authentication;

/// <summary>The claim types the test authentication scheme gives roles and permissions, to match the service's own.</summary>
public sealed class TestAuthenticationOptions
    : AuthenticationSchemeOptions
{
    /// <summary>The claim a role is given as (<see cref="ClaimTypes.Role"/> unless set); <c>IsInRole</c> reads it.</summary>
    public string RoleClaimType { get; set; } = ClaimTypes.Role;

    /// <summary>The claim a permission is given as (<c>permissions</c> unless set), as the service's policies read it.</summary>
    public string PermissionClaimType { get; set; } = "permissions";
}
