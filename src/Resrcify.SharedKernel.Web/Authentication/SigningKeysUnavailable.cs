using Microsoft.AspNetCore.Http;

namespace Resrcify.SharedKernel.Web.Authentication;

/// <summary>
/// Marks a request whose token couldn't be checked because the signing keys were never fetched: nobody knows whether it
/// is valid, so the caller is told to try again, not that the token was refused.
/// </summary>
internal sealed class SigningKeysUnavailable
{
    private static readonly SigningKeysUnavailable Instance = new();

    public static void Mark(HttpContext context)
        => context.Features.Set(Instance);

    public static bool IsMarked(HttpContext context)
        => context.Features.Get<SigningKeysUnavailable>() is not null;
}
