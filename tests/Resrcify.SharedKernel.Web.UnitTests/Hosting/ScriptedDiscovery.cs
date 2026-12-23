using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Resrcify.SharedKernel.Web.UnitTests.Hosting;

/// <summary>The signing keys of a sign-in service that can be down, publish none, or take as long as the test wants.</summary>
internal sealed class ScriptedDiscovery
    : IConfigurationManager<OpenIdConnectConfiguration>,
      IDisposable
{
    public const string Issuer = "https://login.example.com";

    public const string Audience = "orders";

    private const string KeyId = "key-1";

    private readonly RSA _key = RSA.Create(2048);

    private int _fetches;

    private int _refreshes;

    public bool IsDown { get; set; }

    public bool PublishesKeys { get; set; } = true;

    /// <summary>What a fetch waits for before it answers.</summary>
    public Task Answer { get; set; } = Task.CompletedTask;

    public int Fetches
        => Volatile.Read(ref _fetches);

    public int Refreshes
        => Volatile.Read(ref _refreshes);

    public async Task<OpenIdConnectConfiguration> GetConfigurationAsync(CancellationToken cancel)
    {
        Interlocked.Increment(ref _fetches);
        await Answer.WaitAsync(cancel);
        if (IsDown)
            throw new HttpRequestException("The sign-in service is down.");

        var discovery = new OpenIdConnectConfiguration { Issuer = Issuer };
        if (PublishesKeys)
            discovery.SigningKeys.Add(new RsaSecurityKey(_key.ExportParameters(false)) { KeyId = KeyId });
        return discovery;
    }

    public void RequestRefresh()
        => Interlocked.Increment(ref _refreshes);

    /// <summary>A valid token with <paramref name="scope"/>.</summary>
    public string Token(string scope)
        => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            Claims = new Dictionary<string, object> { ["scope"] = scope },
            SigningCredentials = new SigningCredentials(
                new RsaSecurityKey(_key) { KeyId = KeyId },
                SecurityAlgorithms.RsaSha256),
        });

    public void Dispose()
        => _key.Dispose();
}
