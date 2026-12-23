using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Resrcify.SharedKernel.Abstractions.Authorization;
using Resrcify.SharedKernel.ArchitectureTesting.Tests;
using Resrcify.SharedKernel.Web.ComponentTests.Library;
using Resrcify.SharedKernel.Web.ComponentTests.SignIn;
using Resrcify.SharedKernel.Web.Extensions;

namespace Resrcify.SharedKernel.Web.ComponentTests.Authorization;

/// <summary>The rule a service inherits, on the library: its health endpoints and its OpenAPI document are open on purpose.</summary>
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit requires public test classes for discovery.")]
public sealed class LibraryEndpointAccessTests
    : ConventionalEndpointAccessTests
{
    protected override IReadOnlyCollection<string> OpenEndpoints { get; } =
    [
        "GET /opening-hours",
        "ANY /health",
        "ANY /health/ready",
        "ANY /health/live",
        "GET /openapi/{documentName}.json",
    ];

    protected override async Task<IReadOnlyList<EndpointAccess>> EndpointsAsync()
    {
        using var signIn = new SignInService();
        await using var library = LibraryApp.Build(signIn);
        return await library.GetEndpointAccessAsync();
    }
}
