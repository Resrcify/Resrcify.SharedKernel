using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Resrcify.SharedKernel.Web.Authorization;

/// <summary>
/// What <c>AddEndpointPermissions</c> decided, as a metric: <c>endpoint.authorization.requests</c>, one for each call of
/// an endpoint that isn't open, tagged
/// <list type="bullet">
/// <item><c>endpoint</c>: its methods and route pattern, e.g. <c>GET /orders/{id}</c>;</item>
/// <item><c>outcome</c>: <c>allowed</c>, <c>counted</c> (let through, but <see cref="EndpointPermissionMode.Refuse"/>
/// would have refused it) or <c>refused</c>;</item>
/// <item><c>reason</c>: <c>none</c> when allowed, else <c>not_signed_in</c>, <c>invalid_token</c>,
/// <c>keys_unavailable</c> (the login couldn't be checked), <c>permission_missing</c>, <c>access_not_stated</c> or
/// <c>other_requirement</c>;</item>
/// <item><c>client</c>, on what was counted or refused: the calling client by its checked login
/// (<see cref="EndpointPermissionOptions.ClientClaimTypes"/>), <c>unknown</c> without one, <c>other</c> past the first
/// 100 different ones.</item>
/// </list>
/// The service's telemetry (<c>AddServiceTelemetry</c>) subscribes to <see cref="MeterName"/> by its
/// <c>Resrcify.SharedKernel.*</c> prefix.
/// </summary>
public static class EndpointAuthorizationDiagnostics
{
    /// <summary>The meter's name.</summary>
    public const string MeterName = "Resrcify.SharedKernel.Web.Authorization";

    /// <summary>The counter's name.</summary>
    public const string RequestsName = "endpoint.authorization.requests";

    internal const string Allowed = "allowed";

    internal const string Counted = "counted";

    internal const string Refused = "refused";

    private static readonly Meter Meter = new(MeterName);

    private static readonly Counter<long> Requests = Meter.CreateCounter<long>(
        RequestsName,
        description: "Calls of endpoints that aren't open, by what their authorization decided.");

    internal static void RecordAllowed(string endpoint)
        => Requests.Add(
            1,
            new TagList
            {
                { "endpoint", endpoint },
                { "outcome", Allowed },
                { "reason", RefusalReasons.None },
            });

    internal static void RecordRefusal(
        string endpoint,
        string outcome,
        string reason,
        string client)
        => Requests.Add(
            1,
            new TagList
            {
                { "endpoint", endpoint },
                { "outcome", outcome },
                { "reason", reason },
                { "client", client },
            });
}
