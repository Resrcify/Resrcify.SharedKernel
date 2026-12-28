using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.IdentityModel.Tokens;

namespace Resrcify.SharedKernel.Web.ComponentTests.SignIn;

/// <summary>
/// A sign-in service as the standards describe one, in memory: the discovery document, the keys and the token endpoint
/// (client credentials, HTTP Basic). It writes a client's permissions in the claim <see cref="PermissionClaim"/>. Its key
/// is made when it starts.
/// </summary>
internal sealed class SignInService
    : HttpMessageHandler
{
    public const string Issuer = "https://signin.library.test";

    public const string PermissionClaim = "entitlements";

    private const string KeyId = "signing-key-1";

    private readonly RSA _key = RSA.Create(2048);

    private readonly Dictionary<string, Client> _clients = [with(StringComparer.Ordinal)];

    private int _keyRequests;

    private int _tokenRequests;

    public static Uri TokenUrl { get; } = new($"{Issuer}/oauth/token");

    /// <summary>Nothing answers.</summary>
    public bool IsDown { get; set; }

    /// <summary>What every answer waits for.</summary>
    public Task Answer { get; set; } = Task.CompletedTask;

    public int KeyRequests
        => Volatile.Read(ref _keyRequests);

    public int TokenRequests
        => Volatile.Read(ref _tokenRequests);

    /// <summary>The public key as it is published: what an attacker has.</summary>
    public byte[] PublicKey
        => _key.ExportSubjectPublicKeyInfo();

    public void AddClient(
        string id,
        string secret,
        params string[] permissions)
        => _clients.Add(id, new Client(secret, permissions));

    /// <summary>A token with these claims, signed as this service signs.</summary>
    public string Sign(IDictionary<string, object> claims)
        => AccessToken.Signed(claims, KeyId, _key);

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        await Answer.WaitAsync(cancellationToken);
        if (IsDown)
            throw new HttpRequestException("Connection refused");

        var path = request.RequestUri!.AbsolutePath;
        if (path == "/.well-known/openid-configuration")
            return Json(HttpStatusCode.OK, new { issuer = Issuer, jwks_uri = $"{Issuer}/keys" });
        if (path == "/keys")
            return Keys();
        if (path == TokenUrl.AbsolutePath)
            return await TokenAsync(request, cancellationToken);

        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _key.Dispose();
        base.Dispose(disposing);
    }

    private HttpResponseMessage Keys()
    {
        Interlocked.Increment(ref _keyRequests);
        var key = _key.ExportParameters(false);
        return Json(HttpStatusCode.OK, new
        {
            keys = new[]
            {
                new
                {
                    kty = "RSA",
                    use = "sig",
                    kid = KeyId,
                    n = Base64UrlEncoder.Encode(key.Modulus),
                    e = Base64UrlEncoder.Encode(key.Exponent),
                },
            },
        });
    }

    private async Task<HttpResponseMessage> TokenAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _tokenRequests);
        var form = (await request.Content!.ReadAsStringAsync(cancellationToken))
            .Split('&')
            .Select(pair => pair.Split('='))
            .ToDictionary(pair => WebUtility.UrlDecode(pair[0]), pair => WebUtility.UrlDecode(pair[1]), StringComparer.Ordinal);
        if (form.GetValueOrDefault("grant_type") != "client_credentials")
            return Json(HttpStatusCode.BadRequest, new { error = "unsupported_grant_type" });

        // RFC 6749, section 2.3.1: split first, then each part decoded.
        var credentials = Encoding.ASCII
            .GetString(Convert.FromBase64String(request.Headers.Authorization?.Parameter ?? string.Empty))
            .Split(':');
        var id = WebUtility.UrlDecode(credentials[0]);
        if (credentials.Length != 2
            || !_clients.TryGetValue(id, out var client)
            || client.Secret != WebUtility.UrlDecode(credentials[1]))
        {
            return Json(HttpStatusCode.Unauthorized, new { error = "invalid_client" });
        }

        var claims = AccessToken.Claims();
        claims["client_id"] = id;
        claims[PermissionClaim] = client.Permissions;
        return Json(HttpStatusCode.OK, new { access_token = Sign(claims), token_type = "Bearer", expires_in = 3600 });
    }

    private static HttpResponseMessage Json(
        HttpStatusCode status,
        object body)
        => new(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
        };

    public override string ToString()
        => string.Create(CultureInfo.InvariantCulture, $"{Issuer} ({_clients.Count} clients)");

    private sealed record Client(
        string Secret,
        string[] Permissions);
}
