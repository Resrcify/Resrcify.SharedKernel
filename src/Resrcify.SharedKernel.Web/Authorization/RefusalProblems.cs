using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Web.Extensions;

namespace Resrcify.SharedKernel.Web.Authorization;

/// <summary>
/// Gives a refusal the problem details of a failed result, which a caller's <c>ToResultAsync</c> reads back. The scheme
/// has set the status and its headers (<c>WWW-Authenticate</c>) already; an answer it wrote itself is left alone.
/// </summary>
internal static class RefusalProblems
{
    public static async Task WriteAsync(
        HttpContext context,
        AuthorizationPolicy policy,
        string reason)
    {
        var response = context.Response;
        if (response.HasStarted || response.ContentType is not null || response.ContentLength is not null)
            return;

        var error = response.StatusCode switch
        {
            StatusCodes.Status401Unauthorized => NotSignedIn(reason),
            StatusCodes.Status403Forbidden => NotAllowed(policy, reason),
            _ => null,
        };
        if (error is not null)
            await error.ToProblemDetails().ExecuteAsync(context);
    }

    private static Error NotSignedIn(string reason)
        => reason == RefusalReasons.InvalidToken
            ? Error.Unauthorized(ErrorCodes.Authorization.InvalidToken, "The login sent with the request isn't valid here.")
            : Error.Unauthorized(ErrorCodes.Authorization.NotSignedIn, "The request needs a login.");

    private static Error NotAllowed(
        AuthorizationPolicy policy,
        string reason)
        => reason switch
        {
            RefusalReasons.PermissionMissing => Error.Forbidden(
                ErrorCodes.Authorization.PermissionMissing,
                $"The request needs the permission {PermissionsOf(policy)}."),
            RefusalReasons.AccessNotStated => Error.Forbidden(
                ErrorCodes.Authorization.AccessNotStated,
                "The endpoint doesn't say who may call it, so nobody may."),
            _ => Error.Forbidden(
                ErrorCodes.Authorization.NotAllowed,
                "The caller may not use this endpoint."),
        };

    private static string PermissionsOf(AuthorizationPolicy policy)
        => string.Join(
            " and ",
            policy.Requirements
                .OfType<PermissionRequirement>()
                .Select(requirement => string.Join(" or ", requirement.Permissions)));
}
