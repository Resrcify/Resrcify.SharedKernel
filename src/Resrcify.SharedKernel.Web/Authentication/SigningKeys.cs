using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Resrcify.SharedKernel.Web.Authentication;

/// <summary>
/// Whether the sign-in service's signing keys were ever fetched: until then no token can be checked, which says nothing
/// about the token. Asks for them when a token arrives, once however many callers wait, and after a failure not again
/// before <paramref name="retryInterval"/> has passed. Once fetched, the keys are the scheme's own business: it goes on
/// with the ones it has while the sign-in service is down.
/// </summary>
internal sealed partial class SigningKeys(
    JwtBearerOptions scheme,
    TimeSpan retryInterval,
    ILogger<SigningKeys> logger)
{
    private static readonly Task<bool> Available = Task.FromResult(true);

    private static readonly Task<bool> Unavailable = Task.FromResult(false);

    private readonly Lock _gate = new();

    private Task<bool>? _fetch;

    private bool _fetched;

    private DateTimeOffset _pausedUntil = DateTimeOffset.MinValue;

    private DateTimeOffset Now
        => (scheme.TimeProvider ?? TimeProvider.System).GetUtcNow();

    /// <summary>Whether a token can be checked, after asking for the keys if they were never fetched.</summary>
    public Task<bool> AreAvailableAsync(CancellationToken cancellationToken)
        => HasKeysOfItsOwn()
            ? Available
            : LatestFetch().WaitAsync(cancellationToken);

    // A service that was given the keys themselves fetches none.
    private bool HasKeysOfItsOwn()
    {
        var token = scheme.TokenValidationParameters;
        return scheme.ConfigurationManager is null
            || token.IssuerSigningKey is not null
            || token.IssuerSigningKeyResolver is not null
            || token.IssuerSigningKeys?.Any() == true;
    }

    private Task<bool> LatestFetch()
    {
        lock (_gate)
        {
            if (_fetched)
                return Available;
            if (_fetch is { IsCompleted: false })
                return _fetch;
            if (Now < _pausedUntil)
                return Unavailable;

            // On its own, not on the caller's request: the others wait for it when that caller gives up.
            _fetch = Task.Run(FetchAsync);
            return _fetch;
        }
    }

    private async Task<bool> FetchAsync()
    {
        var fetched = await TryFetchAsync();
        lock (_gate)
        {
            _fetched = fetched;
            _pausedUntil = Now + retryInterval;
        }

        return fetched;
    }

    private async Task<bool> TryFetchAsync()
    {
        try
        {
            // Awaited as a plain task: MVC loads this assembly's every type, and one awaiting the configuration itself
            // would need the OpenID Connect package in a service that never checks a token.
            Task discovery = scheme.ConfigurationManager!.GetConfigurationAsync(CancellationToken.None);
            await discovery;
            if (HasKeys(discovery))
                return true;

            scheme.ConfigurationManager.RequestRefresh();
            LogNoKeys(scheme.Authority);
            return false;
        }
        catch (Exception exception)
        {
            LogNotFetched(exception, scheme.Authority, retryInterval);
            return false;
        }
    }

    private static bool HasKeys(Task discovery)
        => ((Task<OpenIdConnectConfiguration>)discovery).Result.SigningKeys.Count > 0;

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "The signing keys of {Authority} couldn't be fetched, so no token can be checked; asked again after {RetryInterval}")]
    private partial void LogNotFetched(Exception exception, string? authority, TimeSpan retryInterval);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "{Authority} published no signing keys, so no token can be checked")]
    private partial void LogNoKeys(string? authority);
}
