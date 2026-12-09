using System.Diagnostics.CodeAnalysis;
using Resrcify.SharedKernel.Results.Primitives;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Results.UnitTests.Primitives;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class OutcomeTests
{
    private static readonly Error Invalid = Error.Validation("Shard.Name", "The name is empty.");

    [Fact]
    public void Switch_ShouldMatchEachCase()
    {
        Describe(Rename("Kessel")).ShouldBe("renamed to Kessel");
        Describe(Rename("taken")).ShouldBe("taken: Shard.NameTaken");
        Describe(Rename("")).ShouldBe("failed: Shard.Name");
    }

    [Fact]
    public void TypedError_ShouldBeAFailureWithItsError()
    {
        var outcome = Rename("taken");

        outcome.IsFailure.ShouldBeTrue();
        outcome.Errors.ShouldHaveSingleItem().ShouldBeOfType<NameTaken>().Type.ShouldBe(ErrorType.Conflict);
    }

    [Fact]
    public void FromFailure_ShouldMakeTheFailureCase_NotTheTypedError()
    {
        var outcome = ResultFactory.Failure<Outcome<Shard, NameTaken>>(Invalid);

        Describe(outcome).ShouldBe("failed: Shard.Name");
    }

    [Fact]
    public void ConversionToAResult_ShouldKeepTheValueOrTheErrors()
    {
        Result<Shard> renamed = Rename("Kessel");
        Result<Shard> taken = Rename("taken");

        renamed.Value.Name.ShouldBe("Kessel");
        taken.Errors.ShouldHaveSingleItem().Code.ShouldBe("Shard.NameTaken");
    }

    [Fact]
    public void Default_ShouldBeAFailureWithUninitialized()
        => Describe(default).ShouldBe("failed: Error.Uninitialized");

    private static Outcome<Shard, NameTaken> Rename(string name)
    {
        if (name.Length == 0)
            return new Failure(Invalid);

        if (name == "taken")
            return new NameTaken(name);

        return new Shard(name);
    }

    private static string Describe(Outcome<Shard, NameTaken> outcome)
        => outcome switch
        {
            Shard shard => $"renamed to {shard.Name}",
            NameTaken taken => $"taken: {taken.Code}",
            Failure failure => $"failed: {failure.Errors[0].Code}",
        };

    internal sealed record Shard(string Name);

    internal sealed class NameTaken(string name)
        : Error("Shard.NameTaken", $"The name {name} is taken.", ErrorType.Conflict);
}
