using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Web.Exceptions;
using Resrcify.SharedKernel.Web.Extensions;

namespace Resrcify.SharedKernel.Web.Authentication;

/// <summary>
/// What the JWT bearer scheme answers beside its own 401: a 503 with <c>Retry-After</c> while the signing keys were never
/// fetched, and <c>WWW-Authenticate: Bearer error="insufficient_scope"</c> on a 403 (RFC 6750). The service's own events
/// run as ever, before these; only the 503 is answered without asking them.
/// </summary>
internal static class JwtBearerAnswers
{
    private const string BearerPrefix = "Bearer ";

    public static void AddTo(
        JwtBearerOptions options,
        TimeSpan retryInterval,
        ILogger<SigningKeys> logger)
    {
        var keys = new SigningKeys(options, retryInterval, logger);
        var own = options.Events ?? new JwtBearerEvents();
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context => FailWithoutKeysAsync(context, own, keys),
            OnTokenValidated = own.TokenValidated,
            OnAuthenticationFailed = own.AuthenticationFailed,
            OnChallenge = context => ChallengeAsync(context, own, retryInterval),
            OnForbidden = context => ForbidAsync(context, own),
        };
    }

    // A request without a token is never held up by the keys.
    private static async Task FailWithoutKeysAsync(
        MessageReceivedContext context,
        JwtBearerEvents own,
        SigningKeys keys)
    {
        await own.MessageReceived(context);
        if (context.Result is not null || !HasToken(context))
            return;
        if (await keys.AreAvailableAsync(context.HttpContext.RequestAborted))
            return;

        SigningKeysUnavailable.Mark(context.HttpContext);
        context.Fail("The signing keys could not be fetched, so the token could not be checked.");
    }

    private static bool HasToken(MessageReceivedContext context)
        => !string.IsNullOrEmpty(context.Token)
            || context.Request.Headers.Authorization.ToString().StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase);

    private static async Task ChallengeAsync(
        JwtBearerChallengeContext context,
        JwtBearerEvents own,
        TimeSpan retryInterval)
    {
        if (!SigningKeysUnavailable.IsMarked(context.HttpContext))
        {
            await own.Challenge(context);
            return;
        }

        context.HandleResponse();
        if (context.Response.HasStarted)
            return;

        var error = new Error(
            ErrorCodes.Authorization.KeysUnavailable,
            "The login sent with the request can't be checked just now; try again.",
            ErrorType.ExternalFailure);
        await UnavailableAnswer.WriteAsync(context.HttpContext, error.ToProblemDetails(), retryInterval);
    }

    private static async Task ForbidAsync(
        ForbiddenContext context,
        JwtBearerEvents own)
    {
        if (!context.Response.HasStarted)
            context.Response.Headers.Append(HeaderNames.WWWAuthenticate, InsufficientScope(context.Options.Challenge));
        await own.Forbidden(context);
    }

    // The scheme's challenge ("Bearer", or "Bearer realm=...") with the reason added, as the scheme does on a 401.
    private static string InsufficientScope(string challenge)
        => challenge.Contains(' ', StringComparison.Ordinal)
            ? $"{challenge}, error=\"insufficient_scope\""
            : $"{challenge} error=\"insufficient_scope\"";
}
