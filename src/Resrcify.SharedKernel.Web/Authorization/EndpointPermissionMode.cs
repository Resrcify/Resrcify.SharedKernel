namespace Resrcify.SharedKernel.Web.Authorization;

/// <summary>What happens to a call an endpoint's permission would refuse. Read once, when the host starts.</summary>
public enum EndpointPermissionMode
{
    /// <summary>
    /// It is refused: 401 to a caller who isn't signed in, 403 to one who is. An endpoint that doesn't say who may call
    /// it is refused to everybody.
    /// </summary>
    Refuse = 0,

    /// <summary>
    /// It is let through, counted and logged: to find the callers that send no login yet, before the service starts to
    /// refuse them. Only what this check alone would refuse is let through; what the service asks for in any other way
    /// (<c>RequireAuthorization()</c>, a role, a policy) is enforced as ever.
    /// </summary>
    Count = 1,
}
