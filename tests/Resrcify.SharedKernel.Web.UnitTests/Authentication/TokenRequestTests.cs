using System;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Resrcify.SharedKernel.Web.Authentication;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Web.UnitTests.Authentication;

/// <summary>The request as RFC 6749 writes it: section 4.4.2 (the form) and section 2.3.1 (who asks).</summary>
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class TokenRequestTests
{
    [Fact]
    public async Task TheGrant_ShouldBeAForm_WithTheSecretInTheHeader()
    {
        var account = Account("shop", "secret");

        using var request = TokenRequest.For(account);

        request.Method.ShouldBe(HttpMethod.Post);
        request.RequestUri.ShouldBe(account.TokenUrl);
        request.Headers.Authorization.ShouldNotBeNull().Scheme.ShouldBe("Basic");
        request.Content.ShouldNotBeNull().Headers.ContentType!.MediaType.ShouldBe("application/x-www-form-urlencoded");
        (await BodyOfAsync(request)).ShouldBe("grant_type=client_credentials");
    }

    // The standard's own order: each part form-encoded, then joined, then base64.
    [Theory]
    [InlineData("shop", "secret", "shop:secret")]
    [InlineData("shop:till", "a:b", "shop%3Atill:a%3Ab")]
    [InlineData("shop", "100%", "shop:100%25")]
    [InlineData("shop", "a+b", "shop:a%2Bb")]
    [InlineData("the shop", "two words", "the+shop:two+words")]
    [InlineData("affär", "smörgås", "aff%C3%A4r:sm%C3%B6rg%C3%A5s")]
    public void Basic_ShouldEncodeTheIdAndTheSecret_BeforeTheyAreJoined(
        string clientId,
        string clientSecret,
        string joined)
    {
        using var request = TokenRequest.For(Account(clientId, clientSecret));

        var sent = Encoding.ASCII.GetString(Convert.FromBase64String(request.Headers.Authorization!.Parameter!));
        sent.ShouldBe(joined);

        var parts = sent.Split(':');
        parts.Length.ShouldBe(2);
        WebUtility.UrlDecode(parts[0]).ShouldBe(clientId);
        WebUtility.UrlDecode(parts[1]).ShouldBe(clientSecret);
    }

    [Fact]
    public async Task Body_ShouldSendTheIdAndTheSecretInTheForm_AndNoHeader()
    {
        var account = Account("shop", "a:b %+å");
        account.ClientAuthentication = ServiceAccountClientAuthentication.Body;

        using var request = TokenRequest.For(account);

        request.Headers.Authorization.ShouldBeNull();
        (await BodyOfAsync(request)).ShouldBe("grant_type=client_credentials&client_id=shop&client_secret=a%3Ab+%25%2B%C3%A5");
    }

    [Fact]
    public async Task TheScopeAndTheProvidersOwnParameters_ShouldBeInTheForm()
    {
        var account = Account("shop", "secret");
        account.Scope = "orders.read orders.write";
        account.Parameters["audience"] = "https://orders.example.com";

        using var request = TokenRequest.For(account);

        (await BodyOfAsync(request)).ShouldBe(
            "grant_type=client_credentials&scope=orders.read+orders.write&audience=https%3A%2F%2Forders.example.com");
    }

    private static ServiceAccountOptions Account(
        string clientId,
        string clientSecret)
        => new()
        {
            TokenUrl = new Uri("https://login.example.com/oauth/token"),
            ClientId = clientId,
            ClientSecret = clientSecret,
        };

    private static Task<string> BodyOfAsync(HttpRequestMessage request)
        => request.Content!.ReadAsStringAsync(TestContext.Current.CancellationToken);
}
