using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Resrcify.SharedKernel.Web.Authentication;

/// <summary>
/// The service account's access token (<see cref="ServiceAccountOptions"/>), asked for when a call needs it and kept. It
/// is renewed early while the calls go on with it, and used to its end when no new one can be had. One request at a
/// time, whoever needs it: a caller that gives up doesn't end it for the others. After a request that failed, or one made
/// because the service called refused the token, the next waits <see cref="Pause"/>, so a service that refuses everything
/// doesn't make each call ask for a login. Only a call that can't go without a token and has none doesn't wait it out:
/// it asks. Neither the token nor the secret is ever logged.
/// </summary>
internal sealed partial class ServiceAccountTokens(
    IHttpClientFactory clientFactory,
    IOptions<ServiceAccountOptions> options,
    TimeProvider time,
    ILogger<ServiceAccountTokens> logger)
    : IDisposable
{
    internal static readonly TimeSpan Pause = TimeSpan.FromSeconds(30);

    private readonly Lock _gate = new();

    private readonly CancellationTokenSource _stopping = new();

    private KeptToken? _token;

    private Task<string?>? _request;

    private bool _lastRequestFailed;

    private DateTimeOffset _pausedUntil = DateTimeOffset.MinValue;

    /// <summary>The request running now or run last, whose end a test waits for: a renewal holds up no call.</summary>
    internal Task LatestRequest
        => _request ?? Task.CompletedTask;

    /// <summary>A token to send, or <see langword="null"/> when the sign-in service gives none.</summary>
    public async Task<string?> GetAsync(CancellationToken cancellationToken)
    {
        var (kept, awaited) = Look();
        if (awaited is null)
            return kept?.AccessToken;

        return await awaited.WaitAsync(cancellationToken)
            ?? (kept?.IsValidAt(time.GetUtcNow()) == true ? kept.AccessToken : null);
    }

    /// <summary>
    /// The service called refused <paramref name="accessToken"/>: when it is still the one kept, the next call asks for
    /// a new one.
    /// </summary>
    public void Refuse(string accessToken)
    {
        lock (_gate)
        {
            if (_token is not null && string.Equals(_token.AccessToken, accessToken, StringComparison.Ordinal))
                _token.WasRefused = true;
        }
    }

    public void Dispose()
    {
        _stopping.Cancel();
        _stopping.Dispose();
    }

    // What a call can use now, and the request it has to wait for, if any.
    private (KeptToken? Kept, Task<string?>? Awaited) Look()
    {
        lock (_gate)
        {
            var now = time.GetUtcNow();
            var kept = _token?.IsValidAt(now) == true
                ? _token
                : null;
            var mustWait = kept is null
                ? MustWaitForToken(now)
                : MustWaitForRenewal(kept, now);

            return (kept, mustWait ? _request : null);
        }
    }

    private bool MustWaitForRenewal(
        KeptToken kept,
        DateTimeOffset now)
    {
        if (now < _pausedUntil || !kept.IsDueAt(now))
            return false;

        StartOrJoin();
        return kept.MustBeReplacedAt(now);
    }

    // Without a token: a call that can go without one waits only for a sign-in service that didn't just fail.
    private bool MustWaitForToken(DateTimeOffset now)
    {
        var mayGoWithout = options.Value.SendWithoutToken && _lastRequestFailed;
        if (mayGoWithout && now < _pausedUntil)
            return false;

        StartOrJoin();
        return !mayGoWithout;
    }

    private void StartOrJoin()
    {
        if (_request is { IsCompleted: false })
            return;

        var afterRefusal = _token?.WasRefused == true;
        _request = Task.Run(() => RequestAsync(afterRefusal), CancellationToken.None);
    }

    private async Task<string?> RequestAsync(bool afterRefusal)
    {
        var account = options.Value;
        var askedAt = time.GetUtcNow();
        var issued = await AskAsync(account);
        lock (_gate)
        {
            _lastRequestFailed = issued is null;
            if (issued is null || afterRefusal)
                _pausedUntil = time.GetUtcNow() + Pause;
            if (issued is not null)
                _token = new KeptToken(issued.AccessToken!, issued.Lifetime, askedAt, account);
        }

        return issued?.AccessToken;
    }

    // Whatever goes wrong is a missing token, not an exception of the call that happened to need it.
    private async Task<TokenAnswer?> AskAsync(ServiceAccountOptions account)
    {
        try
        {
            using var client = clientFactory.CreateClient(ServiceAccountOptions.TokenClientName);
            using var request = TokenRequest.For(account);
            using var response = await client.SendAsync(request, _stopping.Token);
            var answer = await TokenAnswer.ReadAsync(response, _stopping.Token);
            if (answer.AccessToken is not null)
                return answer;

            LogNoToken(account.ClientId, answer.Refusal);
            return null;
        }
        catch (Exception) when (_stopping.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception exception)
        {
            LogNotAsked(exception, account.ClientId);
            return null;
        }
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "The sign-in service gave the service account {ClientId} no token: {Reason}")]
    private partial void LogNoToken(string clientId, string reason);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "The sign-in service couldn't be asked for the token of the service account {ClientId}")]
    private partial void LogNotAsked(Exception exception, string clientId);
}
