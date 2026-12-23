using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Resrcify.SharedKernel.Web.Authorization;

/// <summary>
/// Counts what was decided about each call and logs the refusals, those only counted included: the first of each
/// endpoint, reason and client as a warning, the same again at Debug. Never a token, a header, a claim other than the
/// client's name, or the path the caller sent.
/// </summary>
internal sealed partial class EndpointAuthorizationReport(
    IOptions<EndpointPermissionOptions> options,
    ILogger<EndpointAuthorizationReport> logger)
{
    private const int MaxClients = 100;

    private const int MaxClientLength = 100;

    private const string UnknownClient = "unknown";

    private readonly HashSet<string> _clientClaimTypes = new(
        options.Value.ClientClaimTypes.Count > 0 ? options.Value.ClientClaimTypes : EndpointPermissionOptions.DefaultClientClaimTypes,
        StringComparer.Ordinal);

    private readonly BoundedNames _clients = new(MaxClients, MaxClientLength);

    private readonly ConcurrentDictionary<(string Endpoint, string Reason, string Client), bool> _logged = new();

    /// <summary>The call was let through because only this check would have refused it, and it only counts.</summary>
    public void Counted(
        string endpoint,
        string reason,
        ClaimsPrincipal caller)
    {
        var client = ClientOf(caller);
        EndpointAuthorizationDiagnostics.RecordRefusal(endpoint, EndpointAuthorizationDiagnostics.Counted, reason, client);
        var level = LevelOf(endpoint, reason, client);
        LogCounted(level, endpoint, reason, client);
    }

    /// <summary>The call was refused.</summary>
    public void Refused(
        string endpoint,
        string reason,
        ClaimsPrincipal caller)
    {
        var client = ClientOf(caller);
        EndpointAuthorizationDiagnostics.RecordRefusal(endpoint, EndpointAuthorizationDiagnostics.Refused, reason, client);
        var level = LevelOf(endpoint, reason, client);
        LogRefused(level, endpoint, reason, client);
    }

    // From a login that passed only: anybody can write any name into one that doesn't.
    private string ClientOf(ClaimsPrincipal caller)
    {
        var client = caller.Identities
            .Where(identity => identity.IsAuthenticated)
            .SelectMany(identity => identity.Claims)
            .FirstOrDefault(claim => PermissionClaims.IsOneOf(_clientClaimTypes, claim))?
            .Value;
        return string.IsNullOrWhiteSpace(client)
            ? UnknownClient
            : _clients.Keep(client);
    }

    private LogLevel LevelOf(
        string endpoint,
        string reason,
        string client)
        => _logged.TryAdd((endpoint, reason, client), true)
            ? LogLevel.Warning
            : LogLevel.Debug;

    [LoggerMessage(Message = "{Endpoint} let a caller through that it would refuse ({Reason}, client {Client}): endpoint permissions only count")]
    private partial void LogCounted(LogLevel level, string endpoint, string reason, string client);

    [LoggerMessage(Message = "{Endpoint} refused a caller ({Reason}, client {Client})")]
    private partial void LogRefused(LogLevel level, string endpoint, string reason, string client);
}
