using System;
using System.Globalization;
using System.Security.Claims;
using Resrcify.SharedKernel.Results.Primitives;

namespace Resrcify.SharedKernel.Web.Extensions;

public static class ClaimsPrincipalExtensions
{
    // The user's id as a token calls it, kept under that name when the handler doesn't map a token's claims.
    private const string Subject = "sub";

    /// <summary>
    /// The id of the user signed in, for a sign-in service whose user ids are <see cref="Guid"/>s; a failure
    /// (<see cref="ErrorType.Unauthorized"/>) when there is none.
    /// </summary>
    public static Result<Guid> GetUserId(
        this ClaimsPrincipal user)
        => user.GetUserId<Guid>();

    /// <summary>
    /// The id of the user signed in, as the sign-in service writes it: <c>GetUserId&lt;string&gt;()</c> takes any, and
    /// <c>int</c>, <see cref="Guid"/> or a type of your own only what it can read. The
    /// <see cref="ClaimTypes.NameIdentifier"/> claim, or a token's <c>sub</c>; a failure
    /// (<see cref="ErrorType.Unauthorized"/>) when there is none or it can't be read.
    /// </summary>
    public static Result<TId> GetUserId<TId>(
        this ClaimsPrincipal user)
        where TId : IParsable<TId>
    {
        ArgumentNullException.ThrowIfNull(user);
        var claim = user.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? user.FindFirstValue(Subject);

        return !string.IsNullOrWhiteSpace(claim) && TId.TryParse(claim, CultureInfo.InvariantCulture, out var id)
            ? Result.Success(id)
            : Result.Failure<TId>(MissingUserIdClaim);
    }

    // The caller isn't identified: a 401, not a problem with the request.
    internal static readonly Error MissingUserIdClaim = Error.Unauthorized(
        ErrorCodes.User.MissingUserIdClaim,
        "User Id claim not found or invalid.");
}
