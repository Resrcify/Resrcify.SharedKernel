using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.Tokens;
using Resrcify.SharedKernel.Web.Authentication;
using Resrcify.SharedKernel.Web.UnitTests.Hosting;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Web.UnitTests.Authentication;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class SigningKeysTests
    : IDisposable
{
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(5);

    private readonly ScriptedDiscovery _discovery = new();

    private readonly FakeTimeProvider _time = new();

    private readonly FakeLogger<SigningKeys> _logger = new();

    [Fact]
    public async Task TheKeys_ShouldBeFetchedOnce_AndNeverAskedForAgain()
    {
        var keys = Keys();

        (await AreAvailableAsync(keys)).ShouldBeTrue();
        _discovery.IsDown = true;
        _time.Advance(TimeSpan.FromDays(1));

        (await AreAvailableAsync(keys)).ShouldBeTrue();
        _discovery.Fetches.ShouldBe(1);
    }

    [Fact]
    public async Task AfterAFailure_ShouldWaitBeforeAskingAgain()
    {
        var keys = Keys();
        _discovery.IsDown = true;

        (await AreAvailableAsync(keys)).ShouldBeFalse();
        _discovery.IsDown = false;
        _time.Advance(RetryInterval - TimeSpan.FromTicks(1));
        (await AreAvailableAsync(keys)).ShouldBeFalse();
        _discovery.Fetches.ShouldBe(1);

        _time.Advance(TimeSpan.FromTicks(1));
        (await AreAvailableAsync(keys)).ShouldBeTrue();
        _discovery.Fetches.ShouldBe(2);
    }

    [Fact]
    public async Task ManyCallersAtOnce_ShouldShareOneFetch()
    {
        var keys = Keys();
        var answer = new TaskCompletionSource();
        _discovery.Answer = answer.Task;

        var callers = Enumerable.Range(0, 50).Select(_ => AreAvailableAsync(keys)).ToArray();
        answer.SetResult();

        (await Task.WhenAll(callers)).ShouldAllBe(available => available);
        _discovery.Fetches.ShouldBe(1);
    }

    [Fact]
    public async Task ACallerWhoGivesUp_ShouldNotEndTheFetchTheOthersWaitFor()
    {
        var keys = Keys();
        var answer = new TaskCompletionSource();
        _discovery.Answer = answer.Task;
        using var givesUp = new CancellationTokenSource();

        var impatient = keys.AreAvailableAsync(givesUp.Token);
        var patient = AreAvailableAsync(keys);
        await givesUp.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => impatient);
        answer.SetResult();

        (await patient).ShouldBeTrue();
        _discovery.Fetches.ShouldBe(1);
    }

    [Fact]
    public async Task ASignInServiceWithoutKeys_ShouldBeUnavailable_AndAskedToPublishThemAgain()
    {
        var keys = Keys();
        _discovery.PublishesKeys = false;

        (await AreAvailableAsync(keys)).ShouldBeFalse();

        _discovery.Refreshes.ShouldBe(1);
        _logger.LatestRecord.Message.ShouldBe("https://login.example.com published no signing keys, so no token can be checked");
    }

    [Fact]
    public async Task AServiceWithKeysOfItsOwn_ShouldFetchNone()
    {
        var keys = Keys(new TokenValidationParameters { IssuerSigningKeyResolver = (_, _, _, _) => [] });
        _discovery.IsDown = true;

        (await AreAvailableAsync(keys)).ShouldBeTrue();
        _discovery.Fetches.ShouldBe(0);
    }

    public void Dispose()
        => _discovery.Dispose();

    private SigningKeys Keys(TokenValidationParameters? token = null)
        => new(
            new JwtBearerOptions
            {
                Authority = ScriptedDiscovery.Issuer,
                ConfigurationManager = _discovery,
                TimeProvider = _time,
                TokenValidationParameters = token ?? new TokenValidationParameters(),
            },
            RetryInterval,
            _logger);

    private static Task<bool> AreAvailableAsync(SigningKeys keys)
        => keys.AreAvailableAsync(TestContext.Current.CancellationToken);
}
