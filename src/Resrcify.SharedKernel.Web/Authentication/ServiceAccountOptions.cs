using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;

namespace Resrcify.SharedKernel.Web.Authentication;

/// <summary>
/// The <c>ServiceAccount</c> configuration section of a service calling another service's protected API as itself: its
/// client id and secret at the sign-in service, traded for an access token with the OAuth 2.0 client credentials grant
/// (RFC 6749, section 4.4), which any OAuth 2.0 or OpenID Connect provider speaks (<c>AddServiceAccountTokens</c>).
/// Validated when the host starts. The secret belongs in the environment (<c>ServiceAccount__ClientSecret</c>) or a
/// secret store, never in the repository.
/// </summary>
public sealed class ServiceAccountOptions
{
    /// <summary>The section's name.</summary>
    public const string SectionName = "ServiceAccount";

    /// <summary>The named <c>HttpClient</c> the token is asked for on (add its resilience to what <c>AddServiceAccountTokens</c> returns).</summary>
    public const string TokenClientName = "Resrcify.SharedKernel.ServiceAccount.Token";

    // What the grant itself sends.
    private static readonly string[] ReservedParameters = ["grant_type", "client_id", "client_secret", "scope"];

    /// <summary>The sign-in service's token endpoint, absolute, e.g. <c>https://login.example.com/oauth/token</c>.</summary>
    [Required]
    public Uri? TokenUrl { get; set; }

    /// <summary>
    /// <see cref="TokenUrl"/> must be HTTPS unless this is <see langword="false"/>. The secret and the token travel over
    /// it: turn it off only for a sign-in service reached over a network you trust. Nullable, as a configuration file's
    /// <c>null</c> would turn a plain <see cref="bool"/> off.
    /// </summary>
    public bool? RequireHttps { get; set; }

    /// <summary>The service's client id at the sign-in service.</summary>
    [Required]
    public string ClientId { get; set; } = string.Empty;

    /// <summary>The service's client secret. Never logged.</summary>
    [Required]
    public string ClientSecret { get; set; } = string.Empty;

    /// <summary>How the client id and the secret are sent: HTTP Basic unless set.</summary>
    public ServiceAccountClientAuthentication ClientAuthentication { get; set; } = ServiceAccountClientAuthentication.Basic;

    /// <summary>The scopes asked for, with spaces between them; what the sign-in service grants by itself when empty.</summary>
    public string? Scope { get; set; }

    /// <summary>
    /// What else the sign-in service wants in the request's form, by name, e.g. <c>audience</c> or <c>resource</c>. The
    /// grant's own parameters can't be named here.
    /// </summary>
    public IDictionary<string, string> Parameters { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// After which part of its lifetime a token is renewed while the calls go on with it: half (<c>0.5</c>) unless set,
    /// so the sign-in service may be down for the other half without a call noticing. <c>1</c> renews none early.
    /// </summary>
    public double RenewAfter { get; set; } = 0.5;

    /// <summary>
    /// How long before its expiry a token isn't sent any more unless no new one can be had, so none expires on its way
    /// to the service called: a minute unless set. From then a call waits for the new one.
    /// </summary>
    public TimeSpan RenewBeforeExpiry { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Whether a call is sent without a login when the sign-in service gives none; <see langword="false"/> unless set:
    /// then it is answered with a 503 instead of being sent. For a service called that only counts who sends a login
    /// (<c>EndpointPermissionMode.Count</c>), so the sign-in service being down stops nothing yet.
    /// </summary>
    public bool SendWithoutToken { get; set; }

    /// <summary><see cref="TokenUrl"/> is an absolute http(s) URI.</summary>
    internal bool HasValidTokenUrl
        => TokenUrl is { IsAbsoluteUri: true } url
            && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps);

    /// <summary><see cref="TokenUrl"/> is HTTPS, or needn't be.</summary>
    internal bool HasAllowedScheme
        => RequireHttps is false
            || TokenUrl is not { IsAbsoluteUri: true } url
            || url.Scheme != Uri.UriSchemeHttp;

    /// <summary><see cref="Parameters"/> names none of the grant's own.</summary>
    internal bool HasAllowedParameters
        => !Parameters.Keys.Any(name =>
            string.IsNullOrWhiteSpace(name) || ReservedParameters.Contains(name, StringComparer.OrdinalIgnoreCase));
}
