using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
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

    private const int Hour = 3600;

    private static readonly Uri TokenUrl = new("https://login.example.com/oauth/token");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero));

    private readonly FakeLogger<ServiceAccountTokens> _logger = new();

    [Fact]
    public async Task AToken_ShouldBeKept_ForTheFirstHalfOfItsLife()
    {
        using var signIn = Issuing(expiresIn: Hour);
        using var tokens = Tokens(signIn);

        var first = await GetAsync(tokens);
        _time.Advance(TimeSpan.FromSeconds(Hour / 2) - TimeSpan.FromTicks(1));
        var kept = await GetAsync(tokens);

        first.ShouldBe("token-1");
        kept.ShouldBe("token-1");
        signIn.Calls.ShouldBe(1);
    }

    [Fact]
    public async Task ATokenPastHalfOfItsLife_ShouldBeRenewed_WhileTheCallsGoOnWithIt()
    {
        var renewal = new TaskCompletionSource<HttpResponseMessage>();
        using var signIn = new RecordingHandler(call => call == 1
            ? Task.FromResult(Token("token-1", Hour))
            : renewal.Task);
        using var tokens = Tokens(signIn);
        await GetAsync(tokens);

        _time.Advance(TimeSpan.FromSeconds(Hour / 2));
        var meanwhile = await GetAsync(tokens);
        var again = await GetAsync(tokens);
        using var renewed = Token("token-2", Hour);
        renewal.SetResult(renewed);
        await tokens.LatestRequest;

        meanwhile.ShouldBe("token-1");
        again.ShouldBe("token-1");
        (await GetAsync(tokens)).ShouldBe("token-2");
        signIn.Calls.ShouldBe(2);
    }

    [Fact]
    public async Task ATokenAboutToExpire_ShouldNotBeSent_WhenANewOneCanBeHad()
    {
        using var signIn = Issuing(expiresIn: Hour);
        using var tokens = Tokens(signIn);
        await GetAsync(tokens);

        _time.Advance(TimeSpan.FromSeconds(Hour - 60));

        (await GetAsync(tokens)).ShouldBe("token-2");
    }

    [Fact]
    public async Task AToken_ShouldBeUsedToItsEnd_WhileTheSignInServiceIsDown()
    {
        using var signIn = new RecordingHandler(call => call == 1
            ? Token("token-1", Hour)
            : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        using var tokens = Tokens(signIn);
        await GetAsync(tokens);

        _time.Advance(TimeSpan.FromSeconds(Hour) - TimeSpan.FromTicks(1));
        var last = await GetAsync(tokens);
        _time.Advance(TimeSpan.FromTicks(1));
        var none = await GetAsync(tokens);

        last.ShouldBe("token-1");
        none.ShouldBeNull();
    }

    [Fact]
    public async Task AFailedRenewal_ShouldNotBeTriedAgain_ForHalfAMinute()
    {
        using var signIn = new RecordingHandler(call => call == 1
            ? Token("token-1", Hour)
            : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        using var tokens = Tokens(signIn);
        await GetAsync(tokens);

        _time.Advance(TimeSpan.FromSeconds(Hour / 2));
        await GetAndSettleAsync(tokens);
        _time.Advance(TimeSpan.FromSeconds(30) - TimeSpan.FromTicks(1));
        await GetAndSettleAsync(tokens);
        var paused = signIn.Calls;
        _time.Advance(TimeSpan.FromTicks(1));
        await GetAndSettleAsync(tokens);

        paused.ShouldBe(2);
        signIn.Calls.ShouldBe(3);
    }

    [Fact]
    public async Task ATokenThatLivesNoLongerThanRenewBeforeExpiry_ShouldBeUsedOnce()
    {
        using var signIn = Issuing(expiresIn: 60);
        using var tokens = Tokens(signIn);

        (await GetAsync(tokens)).ShouldBe("token-1");
        (await GetAsync(tokens)).ShouldBe("token-2");
    }

    [Fact]
    public async Task ATokenThatDoesNotSayHowLongItLives_ShouldBeUsedOnce()
    {
        using var signIn = new RecordingHandler(call => RecordingHandler.Json(
            HttpStatusCode.OK,
            $$"""{"access_token":"token-{{call}}","token_type":"Bearer"}"""));
        using var tokens = Tokens(signIn);

        (await GetAsync(tokens)).ShouldBe("token-1");
        (await GetAsync(tokens)).ShouldBe("token-2");
    }

    [Fact]
    public async Task CallersThatNeedATokenAtOnce_ShouldWaitForOneRequest_WhichNoneOfThemEnds()
    {
        var answer = new TaskCompletionSource<HttpResponseMessage>();
        using var signIn = new RecordingHandler(_ => answer.Task);
        using var tokens = Tokens(signIn);
        using var givesUp = new CancellationTokenSource();

        var impatient = tokens.GetAsync(givesUp.Token);
        var callers = Enumerable.Range(0, 5).Select(_ => tokens.GetAsync(TestContext.Current.CancellationToken)).ToArray();
        await givesUp.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => impatient);
        using var issued = Token("token-1", Hour);
        answer.SetResult(issued);

        (await Task.WhenAll(callers)).ShouldAllBe(token => token == "token-1");
        signIn.Calls.ShouldBe(1);
    }

    [Fact]
    public async Task ARefusedToken_ShouldBeRenewedOnce_ThenNotBeforeHalfAMinuteLater()
    {
        using var signIn = Issuing(expiresIn: Hour);
        using var tokens = Tokens(signIn);

        // A service that refuses everything it is sent: a hundred calls, each refused.
        for (var call = 0; call < 100; call++)
            tokens.Refuse((await GetAsync(tokens)).ShouldNotBeNull());
        var withinThePause = signIn.Calls;
        _time.Advance(TimeSpan.FromSeconds(30));
        var afterIt = await GetAsync(tokens);

        withinThePause.ShouldBe(2);
        afterIt.ShouldBe("token-3");
    }

    [Fact]
    public async Task ARefusedToken_ShouldBeSentOn_WhenNoNewOneCanBeHad()
    {
        using var signIn = new RecordingHandler(call => call == 1
            ? Token("token-1", Hour)
            : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        using var tokens = Tokens(signIn);

        tokens.Refuse((await GetAsync(tokens)).ShouldNotBeNull());

        (await GetAsync(tokens)).ShouldBe("token-1");
        signIn.Calls.ShouldBe(2);
    }

    [Fact]
    public async Task ATokenRefusedAfterItWasRenewed_ShouldChangeNothing()
    {
        using var signIn = Issuing(expiresIn: Hour);
        using var tokens = Tokens(signIn);
        await GetAsync(tokens);

        tokens.Refuse("some-older-token");

        (await GetAsync(tokens)).ShouldBe("token-1");
    }

    [Fact]
    public async Task WithoutAToken_ACallThatNeedsOneShouldAskAgainAtOnce()
    {
        using var signIn = new RecordingHandler(call => call == 1
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : Token("token-2", Hour));
        using var tokens = Tokens(signIn);

        (await GetAsync(tokens)).ShouldBeNull();
        (await GetAsync(tokens)).ShouldBe("token-2");
    }

    [Fact]
    public async Task WithoutAToken_ACallThatMayGoWithoutShouldNotWait_ForASignInServiceThatJustFailed()
    {
        var hangs = new TaskCompletionSource<HttpResponseMessage>();
        using var signIn = new RecordingHandler(call => call == 1
            ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))
            : hangs.Task);
        using var tokens = Tokens(signIn, account => account.SendWithoutToken = true);

        (await GetAsync(tokens)).ShouldBeNull();
        (await GetAsync(tokens)).ShouldBeNull();
        var paused = signIn.Calls;
        _time.Advance(TimeSpan.FromSeconds(30));
        (await GetAsync(tokens)).ShouldBeNull();
        using var issued = Token("token-2", Hour);
        hangs.SetResult(issued);
        await tokens.LatestRequest;

        paused.ShouldBe(1);
        (await GetAsync(tokens)).ShouldBe("token-2");
        signIn.Calls.ShouldBe(2);
    }

    [Fact]
    public async Task ARefusedRequest_ShouldBeLoggedWithTheStandardsCode_NotWithWhatTheAnswerSays()
    {
        using var signIn = new RecordingHandler(_ => RecordingHandler.Json(
            HttpStatusCode.Unauthorized,
            $$"""{"error":"invalid_client","error_description":"{{Secret}} is wrong"}"""));
        using var tokens = Tokens(signIn);

        await GetAsync(tokens);

        _logger.LatestRecord.Level.ShouldBe(LogLevel.Warning);
        _logger.LatestRecord.Message.ShouldBe("The sign-in service gave the service account shop no token: 401 invalid_client");
    }

    [Fact]
    public async Task ASignInServiceThatCannotBeReached_ShouldBeNoTokenAndNoException()
    {
        using var signIn = new RecordingHandler(_ => Task.FromException<HttpResponseMessage>(new HttpRequestException("Connection refused")));
        using var tokens = Tokens(signIn);

        (await GetAsync(tokens)).ShouldBeNull();

        _logger.LatestRecord.Message.ShouldBe("The sign-in service couldn't be asked for the token of the service account shop");
        _logger.LatestRecord.Exception.ShouldBeOfType<HttpRequestException>();
    }

    private static Task<string?> GetAsync(ServiceAccountTokens tokens)
        => tokens.GetAsync(TestContext.Current.CancellationToken);

    private static async Task GetAndSettleAsync(ServiceAccountTokens tokens)
    {
        await GetAsync(tokens);
        await tokens.LatestRequest;
    }

    private static RecordingHandler Issuing(int expiresIn)
        => new(call => Token($"token-{call}", expiresIn));

    private static HttpResponseMessage Token(
        string accessToken,
        int expiresIn)
        => RecordingHandler.Json(
            HttpStatusCode.OK,
            $$"""{"access_token":"{{accessToken}}","token_type":"Bearer","expires_in":{{expiresIn}}}""");

    private ServiceAccountTokens Tokens(
        RecordingHandler signIn,
        Action<ServiceAccountOptions>? configure = null)
    {
        var clients = Substitute.For<IHttpClientFactory>();
        clients.CreateClient(ServiceAccountOptions.TokenClientName).Returns(_ => new HttpClient(signIn, disposeHandler: false));
        var account = new ServiceAccountOptions
        {
            TokenUrl = TokenUrl,
            ClientId = "shop",
            ClientSecret = Secret,
        };
        configure?.Invoke(account);
        return new ServiceAccountTokens(clients, Options.Create(account), _time, _logger);
    }
}
