using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;

namespace Resrcify.SharedKernel.Web.Authentication;

/// <summary>The access token request of the OAuth 2.0 client credentials grant (RFC 6749, section 4.4.2): a form, POSTed.</summary>
internal static class TokenRequest
{
    public static HttpRequestMessage For(ServiceAccountOptions account)
        => new(HttpMethod.Post, account.TokenUrl)
        {
            Headers = { Authorization = AuthorizationOf(account) },
            Content = new FormUrlEncodedContent(FormOf(account)),
        };

    private static List<KeyValuePair<string, string>> FormOf(ServiceAccountOptions account)
    {
        List<KeyValuePair<string, string>> form = [new("grant_type", "client_credentials")];
        if (!string.IsNullOrWhiteSpace(account.Scope))
            form.Add(new("scope", account.Scope));
        if (account.ClientAuthentication == ServiceAccountClientAuthentication.Body)
            form.AddRange([new("client_id", account.ClientId), new("client_secret", account.ClientSecret)]);

        form.AddRange(account.Parameters);
        return form;
    }

    // Each form-encoded before they are joined (RFC 6749, section 2.3.1), so a colon in the id stays part of it.
    private static AuthenticationHeaderValue? AuthorizationOf(ServiceAccountOptions account)
        => account.ClientAuthentication == ServiceAccountClientAuthentication.Basic
            ? new("Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes(
                $"{WebUtility.UrlEncode(account.ClientId)}:{WebUtility.UrlEncode(account.ClientSecret)}")))
            : null;
}
