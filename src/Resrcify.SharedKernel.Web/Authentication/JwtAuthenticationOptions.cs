using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;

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

    /// <summary>Every algorithm that signs with a private key and is checked with the public one (RFC 7518).</summary>
    internal static readonly string[] AsymmetricAlgorithms =
    [
        "RS256", "RS384", "RS512",
        "PS256", "PS384", "PS512",
        "ES256", "ES384", "ES512",
    ];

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
    /// The algorithms a token may be signed with; every asymmetric one (<c>RS256</c> to <c>ES512</c>) when empty. Never
    /// <c>none</c> or a shared-secret one (<c>HS256</c>): naming one stops the host's start.
    /// </summary>
    public IList<string> Algorithms { get; } = [];

    /// <summary>
    /// The discovery document and the keys must come over HTTPS unless this is <see langword="false"/>. Whoever can change
    /// them on their way can sign tokens this service accepts: turn it off only for a sign-in service reached over a
    /// network you trust. Nullable, as a configuration file's <c>null</c> would turn a plain <see cref="bool"/> off.
    /// </summary>
    public bool? RequireHttpsMetadata { get; set; }

    /// <summary>
    /// How long after the signing keys couldn't be fetched they are asked for again, and what a caller is told to wait
    /// (<c>Retry-After</c>): five seconds unless set. Only until they were fetched once.
    /// </summary>
    public TimeSpan KeysRetryInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary><see cref="Authority"/> is an absolute http(s) URI.</summary>
    internal bool HasValidAuthority
        => Uri.TryCreate(Authority, UriKind.Absolute, out var authority)
            && (authority.Scheme == Uri.UriSchemeHttp || authority.Scheme == Uri.UriSchemeHttps);

    /// <summary><see cref="Authority"/> is reached over HTTPS, or needn't be.</summary>
    internal bool HasAllowedScheme
        => RequireHttpsMetadata is false
            || Authority?.StartsWith("http:", StringComparison.OrdinalIgnoreCase) != true;

    /// <summary><see cref="Algorithms"/> names asymmetric ones only.</summary>
    internal bool HasAllowedAlgorithms
        => Algorithms.All(algorithm => AsymmetricAlgorithms.Contains(algorithm, StringComparer.Ordinal));
}
