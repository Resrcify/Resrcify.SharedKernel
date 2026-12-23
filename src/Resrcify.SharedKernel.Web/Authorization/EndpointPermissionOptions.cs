using System.Collections.Generic;

namespace Resrcify.SharedKernel.Web.Authorization;

/// <summary>
/// The <c>EndpointPermissions</c> configuration section (<c>AddEndpointPermissions</c>): whether a call without the
/// permission its endpoint needs is refused, and where a caller's permissions are read from. Validated when the host
/// starts, and read then: a change takes a restart.
/// </summary>
public sealed class EndpointPermissionOptions
{
    /// <summary>The section's name.</summary>
    public const string SectionName = "EndpointPermissions";

    internal static readonly string[] DefaultClaimTypes = ["scope"];

    internal static readonly string[] DefaultSpaceSeparatedClaimTypes = ["scope", "scp"];

    internal static readonly string[] DefaultClientClaimTypes = ["client_id", "azp"];

    /// <summary>
    /// Whether a call without its permission is refused (<see cref="EndpointPermissionMode.Refuse"/>, unless set) or let
    /// through and counted (<see cref="EndpointPermissionMode.Count"/>). Any other value stops the host's start.
    /// </summary>
    public EndpointPermissionMode Mode { get; set; } = EndpointPermissionMode.Refuse;

    /// <summary>
    /// The claims that hold a caller's permissions, by the names the sign-in service gives them in its tokens:
    /// <c>scope</c> (the standard's) when empty; others use <c>permissions</c>, <c>roles</c> or <c>scp</c>. A claim
    /// repeated, or given as a list, holds one permission a value. A name listed here replaces the default.
    /// </summary>
    public IList<string> ClaimTypes { get; } = [];

    /// <summary>
    /// Which of <see cref="ClaimTypes"/> hold several permissions in one value, with spaces between them: <c>scope</c>
    /// and <c>scp</c> when empty. Any other claim's value is one permission, spaces and all, so a role called
    /// <c>not admin</c> is never read as <c>admin</c>.
    /// </summary>
    public IList<string> SpaceSeparatedClaimTypes { get; } = [];

    /// <summary>
    /// The claims that name the calling client, for the log and the metric alone: <c>client_id</c> or <c>azp</c> (the
    /// standards') when empty. Name none that says who a person is.
    /// </summary>
    public IList<string> ClientClaimTypes { get; } = [];
}
