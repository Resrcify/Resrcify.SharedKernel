using System;
using System.ComponentModel.DataAnnotations;

namespace Resrcify.SharedKernel.Web.Authentication;

/// <summary>
/// The <c>Jwt</c> configuration section of a service that accepts the JWT access tokens of a sign-in service: any
/// OpenID Connect provider that signs with a private key and publishes the public ones through discovery at
/// <see cref="Authority"/>. The service holds no secret: it fetches the keys from there, and again when the sign-in
/// service changes them.
/// </summary>
public sealed class JwtAuthenticationOptions
{
    /// <summary>The section's name.</summary>
    public const string SectionName = "Jwt";

    /// <summary>
    /// The sign-in service's base URL as this service reaches it, e.g. <c>https://login.example.com</c>: its discovery
    /// document is at <c>/.well-known/openid-configuration</c> below it.
    /// </summary>
    [Required]
    public string Authority { get; set; } = string.Empty;

    /// <summary>The issuer a token must carry (<c>iss</c>), e.g. <c>https://login.example.com</c>.</summary>
    [Required]
    public string Issuer { get; set; } = string.Empty;

    /// <summary>The audience a token must carry (<c>aud</c>): what the sign-in service calls this service, e.g. <c>orders</c>.</summary>
    [Required]
    public string Audience { get; set; } = string.Empty;

    /// <summary>
    /// The discovery document and the keys must come over HTTPS unless this is <see langword="false"/>. Whoever can change
    /// them on their way can sign tokens this service accepts: turn it off only for a sign-in service reached over a
    /// network you trust. Nullable, as a configuration file's <c>null</c> would turn a plain <see cref="bool"/> off.
    /// </summary>
    public bool? RequireHttpsMetadata { get; set; }

    /// <summary><see cref="Authority"/> is an absolute http(s) URI.</summary>
    internal bool HasValidAuthority
        => Uri.TryCreate(Authority, UriKind.Absolute, out var authority)
            && (authority.Scheme == Uri.UriSchemeHttp || authority.Scheme == Uri.UriSchemeHttps);

    /// <summary><see cref="Authority"/> is reached over HTTPS, or needn't be.</summary>
    internal bool HasAllowedScheme
        => RequireHttpsMetadata is false
            || Authority?.StartsWith("http:", StringComparison.OrdinalIgnoreCase) != true;
}
