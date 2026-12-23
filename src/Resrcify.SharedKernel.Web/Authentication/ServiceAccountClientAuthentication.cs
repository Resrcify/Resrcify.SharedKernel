namespace Resrcify.SharedKernel.Web.Authentication;

/// <summary>How a service account's client id and secret are sent to the sign-in service (RFC 6749, section 2.3.1).</summary>
public enum ServiceAccountClientAuthentication
{
    /// <summary>In the <c>Authorization</c> header, HTTP Basic: what every provider must accept (<c>client_secret_basic</c>).</summary>
    Basic = 0,

    /// <summary>In the request's form, <c>client_id</c> and <c>client_secret</c>: for a provider that wants them there (<c>client_secret_post</c>).</summary>
    Body = 1,
}
