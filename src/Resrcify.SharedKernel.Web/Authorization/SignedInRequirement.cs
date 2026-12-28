using Microsoft.AspNetCore.Authorization;

namespace Resrcify.SharedKernel.Web.Authorization;

/// <summary>
/// The caller is signed in, asked by an endpoint that needs a permission. It is a requirement of its own, not ASP.NET
/// Core's, so an endpoint asking for a signed-in caller some other way (<c>RequireAuthorization()</c>) can be told apart.
/// </summary>
internal sealed class SignedInRequirement
    : IAuthorizationRequirement
{
    /// <inheritdoc />
    public override string ToString()
        => $"{nameof(SignedInRequirement)}: the caller must be signed in";
}
