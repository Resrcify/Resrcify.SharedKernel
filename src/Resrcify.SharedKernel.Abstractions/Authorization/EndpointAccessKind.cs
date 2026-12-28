namespace Resrcify.SharedKernel.Abstractions.Authorization;

/// <summary>Who may call an endpoint.</summary>
public enum EndpointAccessKind
{
    /// <summary>The endpoint doesn't say.</summary>
    Unstated = 0,

    /// <summary>Anybody (<c>AllowAnonymous</c>).</summary>
    Open = 1,

    /// <summary>Whoever is signed in, whatever they may do (<c>RequireAuthorization()</c>, <c>[Authorize]</c>).</summary>
    SignedIn = 2,

    /// <summary>Whoever meets a policy or has a role.</summary>
    Policy = 3,

    /// <summary>Whoever has a permission (<c>RequirePermission</c>), and meets whatever else the endpoint asks for.</summary>
    Permission = 4,
}
