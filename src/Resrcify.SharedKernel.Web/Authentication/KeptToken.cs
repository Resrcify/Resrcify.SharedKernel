using System;

namespace Resrcify.SharedKernel.Web.Authentication;

/// <summary>
/// An access token and when it is to be replaced, its lifetime counted from when it was asked for. Not a record: nothing
/// prints it.
/// </summary>
internal sealed class KeptToken(
    string accessToken,
    TimeSpan lifetime,
    DateTimeOffset askedAt,
    ServiceAccountOptions account)
{
    private readonly DateTimeOffset _expiresAt = askedAt + lifetime;

    public string AccessToken { get; } = accessToken;

    /// <summary>The service called refused it.</summary>
    public bool WasRefused { get; set; }

    public bool IsValidAt(DateTimeOffset now)
        => now < _expiresAt;

    /// <summary>A new one is asked for; the calls go on with this one meanwhile.</summary>
    public bool IsDueAt(DateTimeOffset now)
        => now >= askedAt + lifetime * account.RenewAfter
            || MustBeReplacedAt(now);

    /// <summary>The calls wait for a new one, and use this one only if none can be had.</summary>
    public bool MustBeReplacedAt(DateTimeOffset now)
        => WasRefused
            || now >= _expiresAt - account.RenewBeforeExpiry;
}
