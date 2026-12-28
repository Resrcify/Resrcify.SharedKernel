using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.Tokens;
using Resrcify.SharedKernel.Web.ComponentTests.Library;
using Resrcify.SharedKernel.Web.ComponentTests.SignIn;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Web.ComponentTests.Authentication;

/// <summary>Tokens an attacker would send, and a sign-in service that can't be reached.</summary>
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit requires public test classes for discovery.")]
public sealed class AccessTokenTests
    : IDisposable
{
    private const string Books = "/books/7";

    private const string KeyId = "signing-key-1";

    private readonly SignInService _signIn = new();

    private readonly RSA _attackersKey = RSA.Create(2048);

    public static TheoryData<string> Forgeries => new(
        "no algorithm",
        "no algorithm, written differently",
        "the public key as a shared secret",
        "the public key as text as a shared secret",
        "another key under the right name",
        "another key under a name of its own",
        "another key without a name",
        "another key brought along in the header",
        "another key linked to in the header",
        "changed after it was signed",
        "its signature cut off",
        "not a token");

    [Theory]
    [MemberData(nameof(Forgeries))]
    public async Task ATokenTheSignInServiceDidNotSign_ShouldBeRefused(string forgery)
    {
        await using var library = await LibraryApp.StartAsync(_signIn);

        using var response = await library.CallAsync(Books, Forge(forgery));

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.ToString().ShouldStartWith("Bearer error=\"invalid_token\"");
    }

    public static TheoryData<string, object?> WrongClaims => new()
    {
        { "iss", "https://signin.elsewhere.test" },
        { "iss", null },
        { "aud", "another-service" },
        { "aud", null },
        { "exp", -600 },
        { "exp", null },
        { "nbf", 600 },
    };

    [Theory]
    [MemberData(nameof(WrongClaims))]
    public async Task ASignedToken_ThatIsNotForNowAndHere_ShouldBeRefused(
        string claim,
        object? value)
    {
        await using var library = await LibraryApp.StartAsync(_signIn);
        var claims = Permitted();
        if (value is null)
            claims.Remove(claim);
        else
            claims[claim] = value is int seconds ? AccessToken.SecondsFromNow(seconds) : value;

        using var response = await library.CallAsync(Books, _signIn.Sign(claims));

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task TokensWithKeysNobodyKnows_ShouldNotMakeTheServiceAskForTheKeysEachTime()
    {
        await using var library = await LibraryApp.StartAsync(_signIn);

        for (var number = 0; number < 50; number++)
        {
            using var response = await library.CallAsync(Books, AccessToken.Signed(Permitted(), $"key-{number}", _attackersKey));
            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        // The first fetch, and one more in case the sign-in service has a new key.
        _signIn.KeyRequests.ShouldBeLessThanOrEqualTo(2);
    }

    [Fact]
    public async Task ASignInServiceThatIsDown_ShouldStopNeitherTheStartNorWhatNeedsNoLogin()
    {
        _signIn.IsDown = true;
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var library = await LibraryApp.StartAsync(_signIn, also: services => services.AddSingleton<TimeProvider>(time));
        var token = _signIn.Sign(Permitted());

        using var open = await library.CallAsync("/opening-hours");
        using var health = await library.CallAsync("/health/live");
        using var withoutALogin = await library.CallAsync(Books);
        using var withALogin = await library.CallAsync(Books, token);
        _signIn.IsDown = false;
        time.Advance(TimeSpan.FromSeconds(5));
        using var afterwards = await library.CallAsync(Books, token);

        open.StatusCode.ShouldBe(HttpStatusCode.OK);
        health.StatusCode.ShouldBe(HttpStatusCode.OK);
        withoutALogin.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        withALogin.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        withALogin.Headers.RetryAfter!.Delta.ShouldBe(TimeSpan.FromSeconds(5));
        afterwards.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ASignInServiceThatGoesDownLater_ShouldStopNoCallerWithAValidToken()
    {
        await using var library = await LibraryApp.StartAsync(_signIn);
        using var before = await library.CallAsync(Books, _signIn.Sign(Permitted()));

        _signIn.IsDown = true;
        using var after = await library.CallAsync(Books, _signIn.Sign(Permitted()));

        before.StatusCode.ShouldBe(HttpStatusCode.OK);
        after.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ASignInServiceThatTakesItsTime_ShouldBeAskedOnce_AndHoldUpNobodyWithoutALogin()
    {
        var answer = new TaskCompletionSource();
        _signIn.Answer = answer.Task;
        await using var library = await LibraryApp.StartAsync(_signIn);
        var token = _signIn.Sign(Permitted());

        var waiting = Enumerable.Range(0, 20).Select(_ => library.CallAsync(Books, token)).ToArray();
        using var open = await library.CallAsync("/opening-hours");
        using var withoutALogin = await library.CallAsync(Books);
        answer.SetResult();
        var answered = await Task.WhenAll(waiting);

        open.StatusCode.ShouldBe(HttpStatusCode.OK);
        withoutALogin.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        answered.ShouldAllBe(response => response.StatusCode == HttpStatusCode.OK);
        _signIn.KeyRequests.ShouldBe(1);
        foreach (var response in answered)
            response.Dispose();
    }

    [Fact]
    public async Task NoTokenShouldBeInTheLogOrTheAnswer_WhateverIsWrongWithIt()
    {
        var log = new FakeLogCollector();
        await using var library = await LibraryApp.StartAsync(
            _signIn,
            also: services => services.AddLogging(logging => logging
                .SetMinimumLevel(LogLevel.Trace)
                .AddProvider(new FakeLoggerProvider(log))));
        var expired = Permitted();
        expired["exp"] = AccessToken.SecondsFromNow(-600);
        string[] tokens =
        [
            _signIn.Sign(AccessToken.Claims()),
            _signIn.Sign(expired),
            .. Forgeries.Select(forgery => Forge(forgery.Data)),
        ];

        var answers = new StringBuilder();
        foreach (var token in tokens)
        {
            using var response = await library.CallAsync(Books, token);
            answers.Append(response.Headers).Append(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }

        var written = answers + string.Join('\n', log.GetSnapshot().Select(Everything));
        log.Count.ShouldBeGreaterThan(0);
        foreach (var part in tokens.SelectMany(token => token.Split('.')).Where(part => part.Length > 20))
            written.ShouldNotContain(part);
    }

    public void Dispose()
    {
        _signIn.Dispose();
        _attackersKey.Dispose();
    }

    private static Dictionary<string, object> Permitted()
    {
        var claims = AccessToken.Claims();
        claims[SignInService.PermissionClaim] = new[] { "books.read" };
        return claims;
    }

    private string Forge(string forgery)
        => forgery switch
        {
            "no algorithm" => AccessToken.With(new { alg = "none", typ = "JWT" }, Permitted(), _ => []),
            "no algorithm, written differently" => AccessToken.With(new { alg = "nOnE", typ = "JWT", kid = KeyId }, Permitted(), _ => []),
            "the public key as a shared secret" => SharedSecret(_signIn.PublicKey),
            "the public key as text as a shared secret" => SharedSecret(
                Encoding.ASCII.GetBytes(PemEncoding.WriteString("PUBLIC KEY", _signIn.PublicKey))),
            "another key under the right name" => AccessToken.Signed(Permitted(), KeyId, _attackersKey),
            "another key under a name of its own" => AccessToken.Signed(Permitted(), "attackers-key", _attackersKey),
            "another key without a name" => AccessToken.With(new { alg = "RS256", typ = "JWT" }, Permitted(), SignAsAttacker),
            "another key brought along in the header" => AccessToken.With(
                new { alg = "RS256", typ = "JWT", kid = "attackers-key", jwk = AttackersPublicKey() },
                Permitted(),
                SignAsAttacker),
            "another key linked to in the header" => AccessToken.With(
                new { alg = "RS256", typ = "JWT", kid = "attackers-key", jku = "https://attacker.test/keys", x5u = "https://attacker.test/cert" },
                Permitted(),
                SignAsAttacker),
            "changed after it was signed" => Changed(),
            "its signature cut off" => string.Join('.', _signIn.Sign(Permitted()).Split('.').Take(2)) + ".",
            _ => "not.a.token",
        };

    private byte[] SignAsAttacker(byte[] content)
        => _attackersKey.SignData(content, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

    private object AttackersPublicKey()
    {
        var key = _attackersKey.ExportParameters(false);
        return new { kty = "RSA", kid = "attackers-key", n = Base64UrlEncoder.Encode(key.Modulus), e = Base64UrlEncoder.Encode(key.Exponent) };
    }

    private static string SharedSecret(byte[] publicKey)
        => AccessToken.With(
            new { alg = "HS256", typ = "JWT", kid = KeyId },
            Permitted(),
            content => HMACSHA256.HashData(publicKey, content));

    // The claims of another token under the signature of a right one.
    private string Changed()
    {
        var without = _signIn.Sign(AccessToken.Claims()).Split('.');
        var with = _signIn.Sign(Permitted()).Split('.');
        return $"{without[0]}.{with[1]}.{without[2]}";
    }

    private static string Everything(FakeLogRecord entry)
        => $"{entry.Message} {entry.Exception} {string.Join(' ', (entry.StructuredState ?? []).Select(pair => pair.Value))}";
}
