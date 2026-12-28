using System;
using System.Linq;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Resrcify.SharedKernel.Web.Authorization;

/// <summary>
/// What an endpoint is called in the log, the metric and the architecture test: its methods and its route pattern
/// (<c>GET /orders/{id}</c>), never a request's own path or method, which a caller chooses.
/// </summary>
internal static class EndpointNames
{
    private const string AnyMethod = "ANY";

    private static readonly ConditionalWeakTable<Endpoint, string> Names = [];

    public static string Of(Endpoint endpoint)
        => Names.GetValue(endpoint, Describe);

    private static string Describe(Endpoint endpoint)
    {
        if (endpoint is not RouteEndpoint { RoutePattern.RawText: { } pattern })
            return endpoint.DisplayName ?? "(an endpoint without a name)";

        var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? [];
        var method = methods.Count == 0
            ? AnyMethod
            : string.Join(',', methods.Order(StringComparer.Ordinal));
        return $"{method} /{pattern.TrimStart('/')}";
    }
}
