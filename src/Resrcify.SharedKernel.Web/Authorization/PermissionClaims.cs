using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;

namespace Resrcify.SharedKernel.Web.Authorization;

/// <summary>Reads a caller's permissions from the claims <see cref="EndpointPermissionOptions"/> names.</summary>
internal sealed class PermissionClaims(
    EndpointPermissionOptions options)
{
    // Where a token's own claim name is kept when the handler gave the claim a longer type ("roles" becomes a URI).
    private const string OriginalType = "http://schemas.xmlsoap.org/ws/2005/05/identity/claimproperties/ShortTypeName";

    private readonly HashSet<string> _types = new(
        options.ClaimTypes.Count > 0 ? options.ClaimTypes : EndpointPermissionOptions.DefaultClaimTypes,
        StringComparer.Ordinal);

    private readonly HashSet<string> _spaceSeparated = new(
        options.SpaceSeparatedClaimTypes.Count > 0 ? options.SpaceSeparatedClaimTypes : EndpointPermissionOptions.DefaultSpaceSeparatedClaimTypes,
        StringComparer.Ordinal);

    /// <summary>Whether <paramref name="user"/>, signed in, has one of <paramref name="permissions"/>.</summary>
    public bool HoldAnyOf(
        ClaimsPrincipal user,
        IReadOnlyList<string> permissions)
        => user.Identities
            .Where(identity => identity.IsAuthenticated)
            .SelectMany(identity => identity.Claims)
            .SelectMany(PermissionsIn)
            .Any(held => permissions.Contains(held, StringComparer.Ordinal));

    private IEnumerable<string> PermissionsIn(Claim claim)
    {
        if (!IsOneOf(_types, claim))
            return [];

        return IsOneOf(_spaceSeparated, claim)
            ? claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            : [claim.Value];
    }

    /// <summary>Whether <paramref name="claim"/> has one of <paramref name="types"/>, as the claim is called now or as the token called it.</summary>
    internal static bool IsOneOf(
        IReadOnlySet<string> types,
        Claim claim)
        => types.Contains(claim.Type)
            || claim.Properties.TryGetValue(OriginalType, out var original) && types.Contains(original);
}
