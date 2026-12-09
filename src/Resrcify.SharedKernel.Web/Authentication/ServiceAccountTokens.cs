using System;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Web.Extensions;

namespace Resrcify.SharedKernel.Web.Authentication;

/// <summary>
/// The service account's token from Identity (<see cref="ServiceAccountOptions"/>): Identity's JSON
/// <c>client_credentials</c> grant (<c>grant_type</c>, <c>principal</c> = the client id, <c>credential</c> = the secret),
/// kept until <see cref="ServiceAccountOptions.RenewBeforeExpiry"/> before it expires (its <c>expires_in</c>, counted
/// from when it was asked for), then asked for again. One request at a time: callers that need a token while one is
/// being asked for wait for it instead of asking too. A failed request is not kept: the next caller asks again. Neither
/// the token nor the secret is ever logged.
/// </summary>
internal sealed partial class ServiceAccountTokens(
    IHttpClientFactory clientFactory,
    IOptions<ServiceAccountOptions> options,
    TimeProvider time,
    ILogger<ServiceAccountTokens> logger)
    : IDisposable
{
    private const string ClientCredentials = "client_credentials";

    private readonly SemaphoreSlim _oneRequest = new(1, 1);

    private KeptToken? _token;

    /// <summary>A valid token: the kept one, else one asked for now (once, however many callers wait for it).</summary>
    public async Task<Result<string>> GetAsync(CancellationToken cancellationToken)
    {
        var kept = Kept();
        if (kept is not null)
            return kept;

        await _oneRequest.WaitAsync(cancellationToken);
        try
        {
            // Another caller may have got one while this one waited.
            kept = Kept();
            if (kept is not null)
                return kept;

            return await RequestAsync(cancellationToken);
        }
        finally
        {
            _oneRequest.Release();
        }
    }

    /// <summary>
    /// Forgets <paramref name="accessToken"/> when it is the kept one (the service called refused it, e.g. Identity's
    /// keys changed): the next caller asks for a new one.
    /// </summary>
    public void Forget(string accessToken)
    {
        var kept = Volatile.Read(ref _token);
        if (kept is not null && string.Equals(kept.AccessToken, accessToken, StringComparison.Ordinal))
            Interlocked.CompareExchange(ref _token, null, kept);
    }

    public void Dispose()
        => _oneRequest.Dispose();

    private string? Kept()
    {
        var kept = Volatile.Read(ref _token);
        return kept is not null && time.GetUtcNow() < kept.RenewAt
            ? kept.AccessToken
            : null;
    }

    private async Task<Result<string>> RequestAsync(CancellationToken cancellationToken)
    {
        var account = options.Value;
        var askedAt = time.GetUtcNow();
        using var client = clientFactory.CreateClient(ServiceAccountOptions.TokenClientName);
        using var content = JsonContent.Create(new TokenRequest(ClientCredentials, account.ClientId, account.ClientSecret));
        using var response = await client.PostAsync(account.TokenUrl, content, cancellationToken);
        var token = await response.ToResultAsync<TokenResponse>(cancellationToken: cancellationToken);
        if (token.IsFailure)
        {
            LogNoToken(account.ClientId, string.Join(", ", token.Errors.Select(error => error.Code)));
            return Result.Failure<string>(token.Errors);
        }

        if (string.IsNullOrEmpty(token.Value.AccessToken))
        {
            LogNoToken(account.ClientId, ErrorCodes.Http.EmptyContent);
            return Result.Failure<string>(new Error(
                ErrorCodes.Http.EmptyContent,
                "Identity's answer had no access token in it.",
                ErrorType.ExternalFailure));
        }

        Keep(token.Value, askedAt, account.RenewBeforeExpiry);
        return token.Value.AccessToken;
    }

    // Kept until renewBeforeExpiry before it expires; a token that lives no longer than that is used once, not kept.
    private void Keep(
        TokenResponse token,
        DateTimeOffset askedAt,
        TimeSpan renewBeforeExpiry)
    {
        var renewAt = askedAt + TimeSpan.FromSeconds(token.ExpiresIn) - renewBeforeExpiry;
        Volatile.Write(ref _token, renewAt > askedAt ? new KeptToken(token.AccessToken, renewAt) : null);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Identity gave the service account {ClientId} no token: {ErrorCodes}")]
    private partial void LogNoToken(string clientId, string errorCodes);

    private sealed record KeptToken(
        string AccessToken,
        DateTimeOffset RenewAt);

    // Identity's token request, the client_credentials grant.
    private sealed record TokenRequest(
        [property: JsonPropertyName("grant_type")] string GrantType,
        [property: JsonPropertyName("principal")] string Principal,
        [property: JsonPropertyName("credential")] string Credential);

    // Identity's answer, the part read.
    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);
}
