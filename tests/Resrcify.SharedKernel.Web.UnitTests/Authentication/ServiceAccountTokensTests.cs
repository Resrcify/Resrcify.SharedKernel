using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Web.Authentication;
using Resrcify.SharedKernel.Web.UnitTests.Hosting;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Web.UnitTests.Authentication;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class ServiceAccountTokensTests
{
    private const string Secret = "s3cr3t-value";

    private static readonly Uri TokenUrl = new("http://identity-service:22000/api/connect/token");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero));

    private readonly FakeLogger<ServiceAccountTokens> _logger = new();

    [Fact]
    public async Task GetAsync_ShouldAskIdentity_WithTheJsonClientCredentialsGrant()
    {
        using var identity = new RecordingHandler(call => Token($"token-{call}", expiresIn: 3600));
        using var tokens = Tokens(identity);

        var token = await tokens.GetAsync(CancellationToken.None);

        token.Value.ShouldBe("token-1");
        var sent = identity.Requests.Single();
        sent.Uri.ShouldBe(TokenUrl);
        using var body = JsonDocument.Parse(sent.Body!);
        body.RootElement.GetProperty("grant_type").GetString().ShouldBe("client_credentials");
        body.RootElement.GetProperty("principal").GetString().ShouldBe("resrcify.discord");
        body.RootElement.GetProperty("credential").GetString().ShouldBe(Secret);
    }

    [Fact]
    public async Task AToken_ShouldBeKept_UntilRenewBeforeExpiryBeforeItExpires()
    {
        using var identity = new RecordingHandler(call => Token($"token-{call}", expiresIn: 3600));
        using var tokens = Tokens(identity);
        var cancellationToken = CancellationToken.None;

        var first = await tokens.GetAsync(cancellationToken);
        _time.Advance(TimeSpan.FromSeconds(3600 - 60) - TimeSpan.FromTicks(1));
        var kept = await tokens.GetAsync(cancellationToken);
        _time.Advance(TimeSpan.FromTicks(1));
        var renewed = await tokens.GetAsync(cancellationToken);

        first.Value.ShouldBe("token-1");
        kept.Value.ShouldBe("token-1");
        renewed.Value.ShouldBe("token-2");
        identity.Calls.ShouldBe(2);
    }

    [Fact]
    public async Task ATokenThatLivesNoLongerThanRenewBeforeExpiry_ShouldBeUsedOnce_NotKept()
    {
        using var identity = new RecordingHandler(call => Token($"token-{call}", expiresIn: 60));
        using var tokens = Tokens(identity);
        var cancellationToken = CancellationToken.None;

        (await tokens.GetAsync(cancellationToken)).Value.ShouldBe("token-1");
        (await tokens.GetAsync(cancellationToken)).Value.ShouldBe("token-2");
    }

    [Fact]
    public async Task CallersThatNeedATokenAtOnce_ShouldWaitForOneRequest()
    {
        var answer = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var identity = new RecordingHandler(_ => answer.Task);
        using var tokens = Tokens(identity);
        var cancellationToken = CancellationToken.None;

        var callers = Enumerable.Range(0, 5).Select(_ => tokens.GetAsync(cancellationToken)).ToArray();
        using var issued = Token("token-1", expiresIn: 3600);
        answer.SetResult(issued);
        var got = await Task.WhenAll(callers);

        got.Select(token => token.Value).ShouldAllBe(token => token == "token-1");
        identity.Calls.ShouldBe(1);
    }

    [Fact]
    public async Task AFailedRequest_ShouldNotBeKept_AndBeLoggedWithoutTheSecret()
    {
        using var identity = new RecordingHandler(call => call == 1
            ? RecordingHandler.Json(HttpStatusCode.Unauthorized, """{"title":"Unauthorized","status":401,"errors":[{"code":"Identity.InvalidCredentials","message":"No.","type":"Unauthorized"}]}""")
            : Token("token-2", expiresIn: 3600));
        using var tokens = Tokens(identity);
        var cancellationToken = CancellationToken.None;

        var failed = await tokens.GetAsync(cancellationToken);
        var next = await tokens.GetAsync(cancellationToken);

        failed.IsFailure.ShouldBeTrue();
        failed.Errors.Single().Code.ShouldBe("Identity.InvalidCredentials");
        next.Value.ShouldBe("token-2");
        var logged = _logger.Collector.GetSnapshot().Single();
        logged.Level.ShouldBe(LogLevel.Warning);
        logged.Message.ShouldBe("Identity gave the service account resrcify.discord no token: Identity.InvalidCredentials");
        logged.Message.ShouldNotContain(Secret);
    }

    [Fact]
    public async Task AnAnswerWithoutAnAccessToken_ShouldBeAFailure()
    {
        using var identity = new RecordingHandler(_ => RecordingHandler.Json(HttpStatusCode.OK, """{"expires_in":3600}"""));
        using var tokens = Tokens(identity);

        var token = await tokens.GetAsync(CancellationToken.None);

        token.Errors.Single().Code.ShouldBe(ErrorCodes.Http.EmptyContent);
        token.Errors.Single().Type.ShouldBe(ErrorType.ExternalFailure);
    }

    [Fact]
    public async Task Forget_ShouldDropTheKeptToken_OnlyWhenItIsTheOneNamed()
    {
        using var identity = new RecordingHandler(call => Token($"token-{call}", expiresIn: 3600));
        using var tokens = Tokens(identity);
        var cancellationToken = CancellationToken.None;

        await tokens.GetAsync(cancellationToken);
        tokens.Forget("some-older-token");
        var kept = await tokens.GetAsync(cancellationToken);
        tokens.Forget("token-1");
        var renewed = await tokens.GetAsync(cancellationToken);

        kept.Value.ShouldBe("token-1");
        renewed.Value.ShouldBe("token-2");
    }

    private static HttpResponseMessage Token(
        string accessToken,
        int expiresIn)
        => RecordingHandler.Json(
            HttpStatusCode.OK,
            $$"""{"access_token":"{{accessToken}}","token_type":"Bearer","expires_in":{{expiresIn}}}""");

    private ServiceAccountTokens Tokens(RecordingHandler identity)
    {
        var clients = Substitute.For<IHttpClientFactory>();
        clients.CreateClient(ServiceAccountOptions.TokenClientName).Returns(_ => new HttpClient(identity, disposeHandler: false));
        var options = Options.Create(new ServiceAccountOptions
        {
            TokenUrl = TokenUrl,
            ClientId = "resrcify.discord",
            ClientSecret = Secret,
        });
        return new ServiceAccountTokens(clients, options, _time, _logger);
    }
}
