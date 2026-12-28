using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;

namespace Resrcify.SharedKernel.Web.ComponentTests.SignIn;

/// <summary>Writes access tokens (JWT) by hand, the right ones and those an attacker would make.</summary>
internal static class AccessToken
{
    public const string Audience = "library";

    /// <summary>The claims of a valid token: this issuer and audience, an hour to live, no permission.</summary>
    public static Dictionary<string, object> Claims()
        => new(StringComparer.Ordinal)
        {
            ["iss"] = SignInService.Issuer,
            ["aud"] = Audience,
            ["iat"] = SecondsFromNow(0),
            ["nbf"] = SecondsFromNow(0),
            ["exp"] = SecondsFromNow(3600),
        };

    public static long SecondsFromNow(int seconds)
        => DateTimeOffset.UtcNow.AddSeconds(seconds).ToUnixTimeSeconds();

    public static string Signed(
        IDictionary<string, object> claims,
        string keyId,
        RSA key)
    {
        var content = Content(new { alg = "RS256", typ = "at+jwt", kid = keyId }, claims);
        return $"{content}.{Base64UrlEncoder.Encode(key.SignData(Encoding.ASCII.GetBytes(content), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))}";
    }

    /// <summary>A header, the claims and whatever is given as the signature.</summary>
    public static string With(
        object header,
        IDictionary<string, object> claims,
        Func<byte[], byte[]> sign)
    {
        var content = Content(header, claims);
        return $"{content}.{Base64UrlEncoder.Encode(sign(Encoding.ASCII.GetBytes(content)))}";
    }

    private static string Content(
        object header,
        IDictionary<string, object> claims)
        => $"{Base64UrlEncoder.Encode(JsonSerializer.Serialize(header))}.{Base64UrlEncoder.Encode(JsonSerializer.Serialize(claims))}";
}
