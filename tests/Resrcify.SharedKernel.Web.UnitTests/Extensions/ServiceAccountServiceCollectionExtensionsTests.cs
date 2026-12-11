using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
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
    private const string ApiClient = "previews";

    private static readonly Uri ApiUrl = new("http://sandbox-service/api/battles/previews");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task AClientSignedIn_ShouldSendTheTokenAsABearer()
    {
        using var identity = new RecordingHandler(call => Token($"token-{call}"));
        using var api = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var provider = Build(identity, api);

        using var response = await Client(provider).GetAsync(ApiUrl, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        api.Requests.Single().Authorization.ShouldBe("Bearer token-1");
    }

    [Fact]
    public async Task A401_ShouldForgetTheToken_SoTheNextCallAsksForANewOne()
    {
        using var identity = new RecordingHandler(call => Token($"token-{call}"));
        using var api = new RecordingHandler(call => new HttpResponseMessage(call == 1 ? HttpStatusCode.Unauthorized : HttpStatusCode.OK));
        using var provider = Build(identity, api);
        var client = Client(provider);

        using var refused = await client.GetAsync(ApiUrl, TestContext.Current.CancellationToken);
        using var accepted = await client.GetAsync(ApiUrl, TestContext.Current.CancellationToken);
        using var again = await client.GetAsync(ApiUrl, TestContext.Current.CancellationToken);

        refused.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        accepted.StatusCode.ShouldBe(HttpStatusCode.OK);
        api.Requests.Select(request => request.Authorization).ShouldBe(["Bearer token-1", "Bearer token-2", "Bearer token-2"]);
        identity.Calls.ShouldBe(2);
    }

    [Fact]
    public async Task NoToken_ShouldAnswerTheCallWith503SignInFailed_WithoutSendingIt()
    {
        using var identity = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        using var api = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var provider = Build(identity, api);

        using var response = await Client(provider).GetAsync(ApiUrl, TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var error = (await response.ToResultAsync(cancellationToken: TestContext.Current.CancellationToken)).Errors.Single();
        error.Code.ShouldBe(ErrorCodes.ServiceAccount.SignInFailed);
        error.Type.ShouldBe(ErrorType.ExternalFailure);
        api.Calls.ShouldBe(0);
    }

    [Fact]
    public void TheSection_ShouldBeBound_UnderItsName()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Identity:TokenUrl"] = "https://identity.example/api/connect/token",
                ["Identity:ClientId"] = "resrcify.discord",
                ["Identity:ClientSecret"] = "secret",
                ["Identity:RenewBeforeExpiry"] = "00:02:00",
            })
            .Build();
        var services = new ServiceCollection();
        services.AddServiceAccountTokens(configuration, "Identity");
        using var provider = services.BuildServiceProvider();

        var account = provider.GetRequiredService<IOptions<ServiceAccountOptions>>().Value;

        account.TokenUrl.ShouldBe(new Uri("https://identity.example/api/connect/token"));
        account.ClientId.ShouldBe("resrcify.discord");
        account.RenewBeforeExpiry.ShouldBe(TimeSpan.FromMinutes(2));
    }

    public static TheoryData<Uri?, string, TimeSpan, string> Invalid => new()
    {
        { null, "resrcify.discord", TimeSpan.Zero, "TokenUrl" },
        { new Uri("/api/connect/token", UriKind.Relative), "resrcify.discord", TimeSpan.Zero, "must be an absolute http(s) URI" },
        { new Uri("ftp://identity/token"), "resrcify.discord", TimeSpan.Zero, "must be an absolute http(s) URI" },
        { new Uri("http://identity/token"), "", TimeSpan.Zero, "ClientId" },
        { new Uri("http://identity/token"), "resrcify.discord", TimeSpan.FromSeconds(-1), "can't be negative" },
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    public void InvalidOptions_ShouldBeRefused(
        Uri? tokenUrl,
        string clientId,
        TimeSpan renewBeforeExpiry,
        string expected)
    {
        var services = new ServiceCollection();
        services.AddServiceAccountTokens(account =>
        {
            account.TokenUrl = tokenUrl;
            account.ClientId = clientId;
            account.ClientSecret = "secret";
            account.RenewBeforeExpiry = renewBeforeExpiry;
        });
        using var provider = services.BuildServiceProvider();

        var thrown = Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IOptions<ServiceAccountOptions>>().Value);

        thrown.Message.ShouldContain(expected);
    }

    private static HttpResponseMessage Token(string accessToken)
        => RecordingHandler.Json(
            HttpStatusCode.OK,
            $$"""{"access_token":"{{accessToken}}","token_type":"Bearer","expires_in":3600}""");

    private static HttpClient Client(ServiceProvider provider)
        => provider.GetRequiredService<IHttpClientFactory>().CreateClient(ApiClient);

    private ServiceProvider Build(
        RecordingHandler identity,
        RecordingHandler api)
    {
        var services = new ServiceCollection();
        services.AddSingleton<TimeProvider>(_time);
        services
            .AddServiceAccountTokens(account =>
            {
                account.TokenUrl = new Uri("http://identity-service:22000/api/connect/token");
                account.ClientId = "resrcify.discord";
                account.ClientSecret = "secret";
            })
            .ConfigurePrimaryHttpMessageHandler(() => identity);
        services
            .AddHttpClient(ApiClient)
            .ConfigurePrimaryHttpMessageHandler(() => api)
            .AddServiceAccountToken();
        return services.BuildServiceProvider();
    }
}
