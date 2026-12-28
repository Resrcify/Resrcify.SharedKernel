using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Resrcify.SharedKernel.ArchitectureTesting.Layering;
using Resrcify.SharedKernel.ArchitectureTesting.Tests;
using Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Samples;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Tests;

/// <summary>
/// <c>Endpoints_Should_DependOnMediator</c> on this test assembly, standing in for a service's Presentation layer: its
/// <see cref="SampleEndpoints"/> send themselves, through a request endpoint or through the job-run endpoint, and one
/// doesn't.
/// </summary>
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class ConventionalPresentationTestsTests
{
    private static Assembly WithSamples
        => typeof(SampleEndpoints).Assembly;

    [Fact]
    public void MediatorRule_ShouldNameOnlyTheEndpointThatGoesThroughNoMediator()
    {
        var rules = new PresentationLayerTests(WithSamples);

        var failure = Should.Throw<ShouldAssertException>(rules.Endpoints_Should_DependOnMediator);

        failure.Message.ShouldContain(nameof(SampleEndpoints.PlainEndpoint));
        failure.Message.ShouldNotContain(nameof(SampleEndpoints.SendingEndpoint));
        failure.Message.ShouldNotContain(nameof(SampleEndpoints.RequestEndpoint));
        failure.Message.ShouldNotContain(nameof(SampleEndpoints.JobRunEndpoint));
    }

    private sealed class PresentationLayerTests(
        Assembly presentationAssembly)
        : ConventionalPresentationTests(new Dictionary<string, Assembly> { [Layers.Presentation] = presentationAssembly });
}
