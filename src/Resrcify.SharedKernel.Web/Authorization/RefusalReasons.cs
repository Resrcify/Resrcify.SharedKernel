namespace Resrcify.SharedKernel.Web.Authorization;

/// <summary>Why a call was refused, or would have been: the values of the metric's <c>reason</c> tag.</summary>
internal static class RefusalReasons
{
    /// <summary>The call was allowed.</summary>
    public const string None = "none";

    /// <summary>The caller sent no login.</summary>
    public const string NotSignedIn = "not_signed_in";

    /// <summary>The caller sent a login that doesn't pass: expired, for another service, not signed by the sign-in service.</summary>
    public const string InvalidToken = "invalid_token";

    /// <summary>The caller sent a login nobody could check: the sign-in service's keys were never fetched.</summary>
    public const string KeysUnavailable = "keys_unavailable";

    /// <summary>The caller is signed in but has none of the permissions the endpoint needs.</summary>
    public const string PermissionMissing = "permission_missing";

    /// <summary>The endpoint doesn't say who may call it.</summary>
    public const string AccessNotStated = "access_not_stated";

    /// <summary>The caller is signed in but doesn't meet something else the service asks for: a role, a policy of its own.</summary>
    public const string OtherRequirement = "other_requirement";
}
