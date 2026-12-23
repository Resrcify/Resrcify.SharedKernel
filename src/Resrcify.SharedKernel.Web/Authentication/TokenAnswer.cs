using System;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Resrcify.SharedKernel.Web.Authentication;

/// <summary>
/// The token endpoint's answer (RFC 6749, section 5): an access token and how long it lives, or why there is none, in
/// words of this package's own, so what the sign-in service wrote never reaches a log. Not a record: nothing prints it.
/// </summary>
internal sealed class TokenAnswer
{
    private const string Bearer = "Bearer";

    private const int MaxErrorLength = 40;

    /// <summary>The token; <see langword="null"/> when there is none.</summary>
    public string? AccessToken { get; private init; }

    /// <summary>How long the token lives; zero when the answer doesn't say.</summary>
    public TimeSpan Lifetime { get; private init; }

    /// <summary>Why there is no token.</summary>
    public string Refusal { get; private init; } = string.Empty;

    public static async Task<TokenAnswer> ReadAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var body = await BodyOfAsync(response, cancellationToken);
        if (!response.IsSuccessStatusCode)
            return Refused(IsErrorCode(body?.Error) ? $"{(int)response.StatusCode} {body!.Error}" : $"{(int)response.StatusCode}");
        if (body is null)
            return Refused("an answer that can't be read");
        if (body.TokenType is not null && !body.TokenType.Equals(Bearer, StringComparison.OrdinalIgnoreCase))
            return Refused("a token that isn't a bearer token");
        if (!IsBearerToken(body.AccessToken))
            return Refused("an answer without a usable access token");

        return new TokenAnswer
        {
            AccessToken = body.AccessToken,
            Lifetime = TimeSpan.FromSeconds(Math.Clamp(body.ExpiresIn ?? 0, 0, int.MaxValue)),
        };
    }

    private static TokenAnswer Refused(string why)
        => new() { Refusal = why };

    private static async Task<Body?> BodyOfAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        await using var content = await response.Content.ReadAsStreamAsync(cancellationToken);
        try
        {
            return await JsonSerializer.DeserializeAsync<Body>(content, cancellationToken: cancellationToken);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // The standard's error codes look like invalid_client; anything else could be anything, the secret included.
    private static bool IsErrorCode(string? error)
        => error is { Length: > 0 and <= MaxErrorLength }
            && error.All(character => character is >= 'a' and <= 'z' or '_');

    // Visible ASCII without a space: anything else can't be sent in a header.
    private static bool IsBearerToken(string? token)
        => !string.IsNullOrEmpty(token)
            && token.All(character => character is > ' ' and < '\u007f');

    private sealed class Body
    {
        [JsonPropertyName("access_token")]
        public string? AccessToken { get; init; }

        [JsonPropertyName("token_type")]
        public string? TokenType { get; init; }

        [JsonPropertyName("expires_in")]
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public double? ExpiresIn { get; init; }

        [JsonPropertyName("error")]
        public string? Error { get; init; }
    }
}
