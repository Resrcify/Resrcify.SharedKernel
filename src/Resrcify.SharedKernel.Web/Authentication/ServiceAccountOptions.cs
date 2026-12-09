using System;
using System.ComponentModel.DataAnnotations;

namespace Resrcify.SharedKernel.Web.Authentication;

/// <summary>
/// The <c>ServiceAccount</c> configuration section of a service calling another service's protected API as itself: its
/// service account in Resrcify.Identity, traded for a token with Identity's JSON <c>client_credentials</c> grant
/// (<c>AddServiceAccountTokens</c>). Validated when the host starts. In Kubernetes: <c>ServiceAccount__TokenUrl</c>,
/// <c>ServiceAccount__ClientId</c>, <c>ServiceAccount__ClientSecret</c> (the secret by <c>secretKeyRef</c>, never in the
/// repository).
/// </summary>
public sealed class ServiceAccountOptions
{
    public const string SectionName = "ServiceAccount";

    /// <summary>The named <c>HttpClient</c> the token is asked for on (add its resilience to what <c>AddServiceAccountTokens</c> returns).</summary>
    public const string TokenClientName = "Resrcify.ServiceAccount.Token";

    /// <summary>Identity's token endpoint, absolute (e.g. <c>http://identity-service:22000/api/connect/token</c>).</summary>
    [Required]
    public Uri? TokenUrl { get; set; }

    /// <summary>The service account's client id (its user name in Identity).</summary>
    [Required]
    public string ClientId { get; set; } = string.Empty;

    /// <summary>The service account's secret. Never logged.</summary>
    [Required]
    public string ClientSecret { get; set; } = string.Empty;

    /// <summary>
    /// How long before its expiry a token is replaced, so none expires on its way to the service called: a minute
    /// unless set. A token that lives no longer than this is used once, not kept.
    /// </summary>
    public TimeSpan RenewBeforeExpiry { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary><see cref="TokenUrl"/> is an absolute http(s) URI.</summary>
    internal bool HasValidTokenUrl
        => TokenUrl is { IsAbsoluteUri: true } url
            && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps);
}
