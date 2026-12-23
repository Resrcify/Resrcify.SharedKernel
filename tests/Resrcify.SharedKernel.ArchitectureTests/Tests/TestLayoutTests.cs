using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Resrcify.Service.Endpoints;
using Resrcify.SharedKernel.ArchitectureTesting.Tests;
using Resrcify.SharedKernel.Web.UnitTests;

namespace Resrcify.SharedKernel.ArchitectureTests.Tests;

/// <summary>The rule the packages' consumers inherit, on SharedKernel's own test projects.</summary>
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit requires public test classes for discovery.")]
public sealed class TestLayoutTests : ConventionalTestLayoutTests
{
    protected override IReadOnlyDictionary<Type, string> LeftOut { get; } = new Dictionary<Type, string>
    {
        [typeof(HttpResultExtensionsCallShapeTests)] = "It compiles as a service's endpoints do only outside SharedKernel's namespaces.",
        [typeof(WebAssemblyTests)] = "It tests the Web assembly as a whole, no class of it.",
    };
}
