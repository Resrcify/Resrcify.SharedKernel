using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Web.Authentication;
using Resrcify.SharedKernel.Web.Extensions;
using Resrcify.SharedKernel.Web.UnitTests.Hosting;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Web.UnitTests.Extensions;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class ServiceAccountServiceCollectionExtensionsTests
{
    private const string ApiClient = "catalogue";

    private static readonly Uri ApiUrl = new("https://catalogue.example.com/books");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task AClientSignedIn_ShouldSendTheTokenAsABearer()
    {
        using var signIn = new RecordingHandler(call => Token($"token-{call}"));
        using var api = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var provider = Build(signIn, api);

        using var response = await CallAsync(provider);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        api.Requests.Single().Authorization.ShouldBe("Bearer token-1");
    }

    [Fact]
    public async Task A401_ShouldHaveTheTokenRenewed_ForTheNextCall()
    {
        using var signIn = new RecordingHandler(call => Token($"token-{call}"));
        using var api = new RecordingHandler(call => new HttpResponseMessage(call == 1 ? HttpStatusCode.Unauthorized : HttpStatusCode.OK));
        using var provider = Build(signIn, api);

        using var refused = await CallAsync(provider);
        using var accepted = await CallAsync(provider);
        using var again = await CallAsync(provider);

        refused.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        accepted.StatusCode.ShouldBe(HttpStatusCode.OK);
        api.Requests.Select(request => request.Authorization).ShouldBe(["Bearer token-1", "Bearer token-2", "Bearer token-2"]);
        signIn.Calls.ShouldBe(2);
    }

    [Fact]
    public async Task NoToken_ShouldAnswerTheCallWith503SignInFailed_WithoutSendingIt()
    {
        using var signIn = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        using var api = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var provider = Build(signIn, api);

        using var response = await CallAsync(provider);

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var error = (await response.ToResultAsync(cancellationToken: TestContext.Current.CancellationToken)).Errors.Single();
        error.Code.ShouldBe(ErrorCodes.ServiceAccount.SignInFailed);
        error.Type.ShouldBe(ErrorType.ExternalFailure);
        api.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task NoToken_ShouldSendTheCallWithoutOne_WhenItMayGoWithout()
    {
        using var signIn = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        using var api = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var provider = Build(signIn, api, account => account.SendWithoutToken = true);

        using var response = await CallAsync(provider);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        api.Requests.Single().Authorization.ShouldBeNull();
    }

    [Fact]
    public void TheTokenClient_ShouldFollowNoRedirect_AndGiveUpEarly()
    {
        var services = new ServiceCollection();
        services.AddServiceAccountTokens(Configure);
        HttpMessageHandler? primary = null;
        services
            .AddHttpClient(ServiceAccountOptions.TokenClientName)
            .ConfigurePrimaryHttpMessageHandler((handler, _) => primary = handler);
        using var provider = services.BuildServiceProvider();

        using var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient(ServiceAccountOptions.TokenClientName);

        primary.ShouldBeOfType<SocketsHttpHandler>().AllowAutoRedirect.ShouldBeFalse();
        client.Timeout.ShouldBe(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void TheSection_ShouldBeBound_UnderItsName()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Login:TokenUrl"] = "http://login.internal/oauth/token",
                ["Login:RequireHttps"] = "false",
                ["Login:ClientId"] = "shop",
                ["Login:ClientSecret"] = "secret",
                ["Login:ClientAuthentication"] = "Body",
                ["Login:Scope"] = "books.read",
                ["Login:Parameters:audience"] = "catalogue",
                ["Login:RenewAfter"] = "0.8",
                ["Login:RenewBeforeExpiry"] = "00:02:00",
                ["Login:SendWithoutToken"] = "true",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddServiceAccountTokens(configuration, "Login");
        using var provider = services.BuildServiceProvider();

        var account = provider.GetRequiredService<IOptions<ServiceAccountOptions>>().Value;

        account.TokenUrl.ShouldBe(new Uri("http://login.internal/oauth/token"));
        account.ClientId.ShouldBe("shop");
        account.ClientAuthentication.ShouldBe(ServiceAccountClientAuthentication.Body);
        account.Scope.ShouldBe("books.read");
        account.Parameters.ShouldBe(new Dictionary<string, string> { ["audience"] = "catalogue" });
        account.RenewAfter.ShouldBe(0.8);
        account.RenewBeforeExpiry.ShouldBe(TimeSpan.FromMinutes(2));
        account.SendWithoutToken.ShouldBeTrue();
    }

    [Theory]
    [InlineData("TokenUrl", null, "TokenUrl")]
    [InlineData("TokenUrl", "/oauth/token", "ServiceAccount:TokenUrl must be an absolute http(s) URI.")]
    [InlineData("TokenUrl", "ftp://login.example.com/token", "ServiceAccount:TokenUrl must be an absolute http(s) URI.")]
    [InlineData("TokenUrl", "http://login.example.com/token", "ServiceAccount:TokenUrl must be an https URI, unless ServiceAccount:RequireHttps is false.")]
    [InlineData("ClientId", null, "ClientId")]
    [InlineData("ClientSecret", null, "ClientSecret")]
    [InlineData("ClientAuthentication", "7", "ServiceAccount:ClientAuthentication is Basic or Body.")]
    [InlineData("RenewAfter", "0", "ServiceAccount:RenewAfter")]
    [InlineData("RenewAfter", "1.1", "ServiceAccount:RenewAfter")]
    [InlineData("RenewBeforeExpiry", "-00:00:01", "ServiceAccount:RenewBeforeExpiry can't be negative.")]
    [InlineData("Parameters:client_secret", "other", "ServiceAccount:Parameters can't name")]
    [InlineData("Parameters:Grant_Type", "password", "ServiceAccount:Parameters can't name")]
    public void AnInvalidSection_ShouldBeRefused(
        string setting,
        string? value,
        string expected)
    {
        var settings = new Dictionary<string, string?>
        {
            ["ServiceAccount:TokenUrl"] = "https://login.example.com/oauth/token",
            ["ServiceAccount:ClientId"] = "shop",
            ["ServiceAccount:ClientSecret"] = "the-secret-itself",
        };
        settings[$"ServiceAccount:{setting}"] = value;
        var services = new ServiceCollection();
        services.AddServiceAccountTokens(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        using var provider = services.BuildServiceProvider();

        var thrown = Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IOptions<ServiceAccountOptions>>().Value);

        thrown.Message.ShouldContain(expected);
        thrown.Message.ShouldNotContain("the-secret-itself");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("true")]
    public void AnHttpTokenUrl_ShouldBeRefused_UnlessHttpsIsTurnedOff(string? requireHttps)
    {
        var settings = new Dictionary<string, string?>
        {
            ["ServiceAccount:TokenUrl"] = "http://login.example.com/oauth/token",
            ["ServiceAccount:RequireHttps"] = requireHttps,
            ["ServiceAccount:ClientId"] = "shop",
            ["ServiceAccount:ClientSecret"] = "secret",
        };
        var services = new ServiceCollection();
        services.AddServiceAccountTokens(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        using var provider = services.BuildServiceProvider();

        Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IOptions<ServiceAccountOptions>>().Value)
            .Message.ShouldContain("must be an https URI");
    }

    private static HttpResponseMessage Token(string accessToken)
        => RecordingHandler.Json(
            HttpStatusCode.OK,
            $$"""{"access_token":"{{accessToken}}","token_type":"Bearer","expires_in":3600}""");

    private static Task<HttpResponseMessage> CallAsync(ServiceProvider provider)
        => provider
            .GetRequiredService<IHttpClientFactory>()
            .CreateClient(ApiClient)
            .GetAsync(ApiUrl, TestContext.Current.CancellationToken);

    private static void Configure(ServiceAccountOptions account)
    {
        account.TokenUrl = new Uri("https://login.example.com/oauth/token");
        account.ClientId = "shop";
        account.ClientSecret = "secret";
    }

    private ServiceProvider Build(
        RecordingHandler signIn,
        RecordingHandler api,
        Action<ServiceAccountOptions>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(_time);
        services
            .AddServiceAccountTokens(account =>
            {
                Configure(account);
                configure?.Invoke(account);
            })
            .ConfigurePrimaryHttpMessageHandler(() => signIn);
        services
            .AddHttpClient(ApiClient)
            .ConfigurePrimaryHttpMessageHandler(() => api)
            .AddServiceAccountToken();
        return services.BuildServiceProvider();
    }
}
