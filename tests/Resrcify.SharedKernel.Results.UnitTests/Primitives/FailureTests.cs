using System;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Resrcify.SharedKernel.Results.Primitives;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Results.UnitTests.Primitives;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class FailureTests
{
    private static readonly Error First = Error.Validation("Name.Empty", "The name is empty.");
    private static readonly Error Second = Error.Validation("Name.Long", "The name is too long.");

    [Fact]
    public void Constructor_ShouldKeepTheErrorsInOrder()
        => new Failure([First, Second]).Errors.ShouldBe([First, Second]);

    [Fact]
    public void Constructor_ShouldCopyTheList_SoTheCallerCantChangeIt()
    {
        Error[] errors = [First, Second];
        var failure = new Failure(errors);

        errors[0] = Second;

        failure.Errors.ShouldBe([First, Second]);
    }

    [Fact]
    public void Constructor_ShouldThrow_WhenThereAreNoErrors()
    {
        Should.Throw<ArgumentException>(() => new Failure(Array.Empty<Error>()));
        Should.Throw<ArgumentException>(() => new Failure(ImmutableArray<Error>.Empty));
    }

    [Fact]
    public void Constructor_ShouldThrow_WhenAnErrorIsNoneOrNull()
    {
        Should.Throw<ArgumentException>(() => new Failure([First, Error.None]));
        Should.Throw<ArgumentException>(() => new Failure([First, null!]));
        Should.Throw<InvalidOperationException>(() => new Failure(Error.None));
        Should.Throw<ArgumentNullException>(() => new Failure((Error)null!));
    }

    [Fact]
    public void Default_ShouldHoldUninitialized()
        => default(Failure).Errors.ShouldBe([Error.Uninitialized]);

    [Fact]
    public void Equality_ShouldCompareTheErrorsInOrder()
    {
        new Failure([First, Second]).ShouldBe(new Failure([First, Second]));
        (new Failure([First, Second]) == new Failure([First, Second])).ShouldBeTrue();
        new Failure([First, Second]).ShouldNotBe(new Failure([Second, First]));
        new Failure([First, Second]).GetHashCode().ShouldBe(new Failure([First, Second]).GetHashCode());
    }
}
