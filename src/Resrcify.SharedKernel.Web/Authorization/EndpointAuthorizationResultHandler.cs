using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Resrcify.SharedKernel.Web.Authentication;

namespace Resrcify.SharedKernel.Web.Authorization;

/// <summary>
/// Answers what ASP.NET Core's authorization middleware decided about a call: an allowed one goes on; a refused one gets
/// its scheme's own answer (401 or 403, or 503 when its login can't be checked) with problem details; one that
/// <see cref="EndpointPermissionMode.Count"/> lets through goes on, counted. It decides nothing itself: what it can't tell
/// to be this check's own refusal stays one.
/// </summary>
internal sealed class EndpointAuthorizationResultHandler(
    IOptions<EndpointPermissionOptions> options,
    IAuthorizationService authorization,
    EndpointAuthorizationReport report)
    : IAuthorizationMiddlewareResultHandler
{
    // A call that reached no endpoint but something else in the pipeline: files served by a middleware, for example.
    private const string NoEndpoint = "(no endpoint)";

    private readonly AuthorizationMiddlewareResultHandler _standard = new();

    private bool OnlyCounts
        => options.Value.Mode == EndpointPermissionMode.Count;

    public async Task HandleAsync(
        RequestDelegate next,
        HttpContext context,
        AuthorizationPolicy policy,
        PolicyAuthorizationResult authorizeResult)
    {
        var endpoint = context.GetEndpoint();
        if (authorizeResult.Succeeded)
        {
            EndpointAuthorizationDiagnostics.RecordAllowed(endpoint is null ? NoEndpoint : EndpointNames.Of(endpoint));
            await next(context);
        }
        else if (endpoint is null)
            await AnswerWithoutEndpointAsync(next, context);
        else if (IsRoutingsOwnAnswer(endpoint))
            await next(context);
        else
            await AnswerRefusalAsync(next, context, policy, authorizeResult, EndpointNames.Of(endpoint));
    }

    // A path nobody mapped is a 404, not a refusal. What a later middleware would have answered there is refused with
    // the same 404: it says no more about who may see it than an endpoint without a statement.
    private async Task AnswerWithoutEndpointAsync(
        RequestDelegate next,
        HttpContext context)
    {
        if (!OnlyCounts)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        await next(context);
        if (context.Response.StatusCode != StatusCodes.Status404NotFound)
            report.Counted(NoEndpoint, RefusalReasons.AccessNotStated, context.User);
    }

    // Routing answers a method or content type no endpoint takes (405, 415) with an endpoint of its own, which can't say
    // who may call it.
    private static bool IsRoutingsOwnAnswer(Endpoint endpoint)
        => endpoint is not RouteEndpoint
            && endpoint.Metadata.Count == 0
            && endpoint.RequestDelegate?.Method.DeclaringType?.Assembly == typeof(RouteEndpoint).Assembly;

    private async Task AnswerRefusalAsync(
        RequestDelegate next,
        HttpContext context,
        AuthorizationPolicy policy,
        PolicyAuthorizationResult authorizeResult,
        string endpoint)
    {
        var failure = await FailureOfAsync(context, policy, authorizeResult);
        var reason = await ReasonOfAsync(context, policy, failure);
        if (OnlyCounts && IsOwnRefusal(failure))
        {
            report.Counted(endpoint, reason, context.User);
            await next(context);
            return;
        }

        report.Refused(endpoint, reason, context.User);
        await _standard.HandleAsync(next, context, policy, authorizeResult);
        await RefusalProblems.WriteAsync(context, policy, reason);
    }

    // The middleware tells what failed for a signed-in caller only; for anybody else it is asked again.
    private async Task<AuthorizationFailure?> FailureOfAsync(
        HttpContext context,
        AuthorizationPolicy policy,
        PolicyAuthorizationResult authorizeResult)
        => authorizeResult.AuthorizationFailure
            ?? (await authorization.AuthorizeAsync(context.User, context, policy.Requirements)).Failure;

    // Only what this check asks for failed, and no handler of the service said no outright.
    private static bool IsOwnRefusal(AuthorizationFailure? failure)
        => failure is { FailCalled: false }
            && failure.FailedRequirements.Any()
            && failure.FailedRequirements.All(EndpointPermissionPolicies.IsOwn);

    private static async Task<string> ReasonOfAsync(
        HttpContext context,
        AuthorizationPolicy policy,
        AuthorizationFailure? failure)
    {
        if (policy.Requirements.Any(requirement => requirement is StatedAccessRequirement))
            return RefusalReasons.AccessNotStated;

        if (IsSignedIn(context.User))
            return IsOwnRefusal(failure)
                ? RefusalReasons.PermissionMissing
                : RefusalReasons.OtherRequirement;

        if (SigningKeysUnavailable.IsMarked(context))
            return RefusalReasons.KeysUnavailable;

        return await SentALoginThatFailedAsync(context, policy)
            ? RefusalReasons.InvalidToken
            : RefusalReasons.NotSignedIn;
    }

    private static bool IsSignedIn(ClaimsPrincipal caller)
        => caller.Identities.Any(identity => identity.IsAuthenticated);

    // Each scheme keeps what it found for the request, so asking again costs nothing.
    private static async Task<bool> SentALoginThatFailedAsync(
        HttpContext context,
        AuthorizationPolicy policy)
    {
        foreach (var scheme in await SchemesOfAsync(context, policy))
        {
            var login = await context.AuthenticateAsync(scheme);
            if (login.Failure is not null)
                return true;
        }

        return false;
    }

    private static async Task<IReadOnlyList<string>> SchemesOfAsync(
        HttpContext context,
        AuthorizationPolicy policy)
    {
        if (policy.AuthenticationSchemes.Count > 0)
            return policy.AuthenticationSchemes;

        var schemes = context.RequestServices.GetService<IAuthenticationSchemeProvider>();
        var standard = schemes is null
            ? null
            : await schemes.GetDefaultAuthenticateSchemeAsync();
        return standard is null
            ? []
            : [standard.Name];
    }
}
