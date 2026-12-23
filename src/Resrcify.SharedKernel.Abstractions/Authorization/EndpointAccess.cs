using System.Collections.Generic;

namespace Resrcify.SharedKernel.Abstractions.Authorization;

/// <summary>
/// Who may call one of an app's endpoints, as the app decides it when it runs: read by Web's
/// <c>GetEndpointAccessAsync()</c> and checked by ArchitectureTesting's <c>ConventionalEndpointAccessTests</c>.
/// </summary>
/// <param name="Endpoint">The endpoint's methods and route pattern, e.g. <c>GET /orders/{id}</c>.</param>
/// <param name="Kind">Who may call it.</param>
/// <param name="Permissions">The permissions it names, on an open endpoint too, where they protect nothing.</param>
public sealed record EndpointAccess(
    string Endpoint,
    EndpointAccessKind Kind,
    IReadOnlyList<string> Permissions);
