using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace Resrcify.SharedKernel.Mediator.UnitTests.TelemetryCapture;

/// <summary>
/// The tests that listen to the mediator's spans and durations, one at a time: a listener hears every request in the
/// process, so another test's request of the same type would reach it.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit collection definitions must be public")]
public sealed class MediatorTelemetryCollection
{
    public const string Name = nameof(MediatorTelemetryCollection);

    // Only named by [Collection]; xUnit never creates it.
    private MediatorTelemetryCollection()
    {
    }
}
