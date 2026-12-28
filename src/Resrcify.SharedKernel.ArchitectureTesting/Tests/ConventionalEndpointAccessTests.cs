using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using Resrcify.SharedKernel.Abstractions.Authorization;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.ArchitectureTesting.Tests;

/// <summary>
/// Every endpoint of the app says who may call it, checked on the endpoints the app itself maps, those a package or the
/// framework adds included:
/// <list type="bullet">
///   <item>none says nothing (<see cref="Endpoints_Should_SayWhoMayCallThem"/>): it names a permission
///   (<c>RequirePermission</c>), a policy or a role, or is open on purpose (<c>AllowAnonymous</c>);</item>
///   <item>an open one is in <see cref="OpenEndpoints"/> (<see cref="OpenEndpoints_Should_BeListed"/>), also one that
///   names a permission as well: <c>AllowAnonymous</c> wins, wherever it was said;</item>
///   <item>one that wants only a login, whoever it is, is in <see cref="SignedInEndpoints"/>
///   (<see cref="SignedInEndpoints_Should_BeListed"/>): often a permission was forgotten there;</item>
///   <item>the lists name nothing that isn't so any more (<see cref="Lists_Should_NameOnlyEndpointsThatAreSo"/>).</item>
/// </list>
/// The app is built once for the class.
/// </summary>
/// <example>
/// <code>
/// public sealed class EndpointAccessTests : ConventionalEndpointAccessTests
/// {
///     protected override IReadOnlyCollection&lt;string&gt; OpenEndpoints { get; } = ["ANY /health/live", "GET /opening-hours"];
///
///     protected override async Task&lt;IReadOnlyList&lt;EndpointAccess&gt;&gt; EndpointsAsync()
///     {
///         await using var app = ShopApp.Build([]);      // what the host's own Program builds, not started
///         return await app.GetEndpointAccessAsync();    // Resrcify.SharedKernel.Web
///     }
/// }
/// </code>
/// </example>
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit discovers tests on public abstract bases via inheritance.")]
public abstract class ConventionalEndpointAccessTests
{
    private static readonly ConcurrentDictionary<Type, Lazy<Task<IReadOnlyList<EndpointAccess>>>> EndpointsByTestClass = new();

    /// <summary>The app's endpoints: what Web's <c>GetEndpointAccessAsync()</c> reads from the app.</summary>
    protected abstract Task<IReadOnlyList<EndpointAccess>> EndpointsAsync();

    /// <summary>The endpoints anybody may call, by methods and route pattern, e.g. <c>GET /opening-hours</c>.</summary>
    protected virtual IReadOnlyCollection<string> OpenEndpoints { get; } = [];

    /// <summary>The endpoints whoever is signed in may call, e.g. <c>GET /me</c>.</summary>
    protected virtual IReadOnlyCollection<string> SignedInEndpoints { get; } = [];

    [Fact]
    public virtual async Task Endpoints_Should_SayWhoMayCallThem()
        => (await OfKindAsync(EndpointAccessKind.Unstated))
            .Select(endpoint => $"{endpoint.Endpoint} → doesn't say who may call it: RequirePermission(...), or AllowAnonymous() and a place in {nameof(OpenEndpoints)}")
            .ShouldBeEmpty();

    [Fact]
    public virtual async Task OpenEndpoints_Should_BeListed()
        => (await OfKindAsync(EndpointAccessKind.Open))
            .Where(endpoint => !IsIn(OpenEndpoints, endpoint))
            .Select(endpoint => endpoint.Permissions.Count == 0
                ? $"{endpoint.Endpoint} → is open, and not in {nameof(OpenEndpoints)}"
                : $"{endpoint.Endpoint} → is open though it names {string.Join(", ", endpoint.Permissions)}: AllowAnonymous wins")
            .ShouldBeEmpty();

    [Fact]
    public virtual async Task SignedInEndpoints_Should_BeListed()
        => (await OfKindAsync(EndpointAccessKind.SignedIn))
            .Where(endpoint => !IsIn(SignedInEndpoints, endpoint))
            .Select(endpoint => $"{endpoint.Endpoint} → lets in whoever is signed in, and isn't in {nameof(SignedInEndpoints)}")
            .ShouldBeEmpty();

    /// <summary>An endpoint that is gone, or protected by now, is taken off its list.</summary>
    [Fact]
    public virtual async Task Lists_Should_NameOnlyEndpointsThatAreSo()
        => (await StaleAsync(OpenEndpoints, EndpointAccessKind.Open, "no open endpoint"))
            .Concat(await StaleAsync(SignedInEndpoints, EndpointAccessKind.SignedIn, "no endpoint that wants only a login"))
            .ShouldBeEmpty();

    private async Task<IEnumerable<string>> StaleAsync(
        IReadOnlyCollection<string> listed,
        EndpointAccessKind kind,
        string isNone)
    {
        var endpoints = await OfKindAsync(kind);
        return listed
            .Where(name => !endpoints.Any(endpoint => IsSame(name, endpoint.Endpoint)))
            .Select(name => $"{name} → is {isNone}: take it off the list");
    }

    private async Task<EndpointAccess[]> OfKindAsync(EndpointAccessKind kind)
    {
        var endpoints = await EndpointsByTestClass
            .GetOrAdd(GetType(), _ => new(EndpointsAsync))
            .Value;
        endpoints.ShouldNotBeEmpty("The app has no endpoints, so nothing was checked: read them after they are mapped.");
        return [.. endpoints.Where(endpoint => endpoint.Kind == kind)];
    }

    private static bool IsIn(
        IReadOnlyCollection<string> listed,
        EndpointAccess endpoint)
        => listed.Any(name => IsSame(name, endpoint.Endpoint));

    // Routes are matched whatever their case.
    private static bool IsSame(
        string listed,
        string endpoint)
        => string.Equals(listed, endpoint, StringComparison.OrdinalIgnoreCase);
}
