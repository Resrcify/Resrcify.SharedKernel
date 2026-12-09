using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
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
    private static readonly Error Missing = Error.NotFound("Shard.NotFound", "No such shard.");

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

    // Each of these methods returns its case without a cast or a factory: the conversions compile, or the test project
    // doesn't build.
    [Fact]
    public void AnOutcome_ShouldTakeTheValueTheTypedErrorAndEveryFailureShapeWithoutACast()
    {
        static Outcome<Shard, NameTaken> FromValue() => new Shard("Kessel");
        static Outcome<Shard, NameTaken> FromTypedError() => new NameTaken("Kessel");
        static Outcome<Shard, NameTaken> FromError() => Invalid;
        static Outcome<Shard, NameTaken> FromErrorArray() => new[] { Invalid, Missing };
        static Outcome<Shard, NameTaken> FromImmutableArray() => Result.Failure<int>([Invalid, Missing]).Errors;
        static Outcome<Shard, NameTaken> FromFailure() => new Failure(Invalid);

        Describe(FromValue()).ShouldBe("renamed to Kessel");
        Describe(FromTypedError()).ShouldBe("taken: Shard.NameTaken");
        Describe(FromError()).ShouldBe("failed: Shard.Name");
        FromErrorArray().Errors.ShouldBe([Invalid, Missing]);
        Describe(FromImmutableArray()).ShouldBe("failed: Shard.Name");
        Describe(FromFailure()).ShouldBe("failed: Shard.Name");
    }

    [Fact]
    public void ATypedErrorHeldAsAnError_ShouldStillBeTheTypedErrorCase()
    {
        Error taken = new NameTaken("Kessel");

        Outcome<Shard, NameTaken> outcome = taken;

        Describe(outcome).ShouldBe("taken: Shard.NameTaken");
    }

    [Fact]
    public void ANullValue_ShouldBeAFailureWithNullValue()
    {
        Shard? missing = null;

        Outcome<Shard, NameTaken> outcome = missing;

        outcome.Errors.ShouldBe([Error.NullValue]);
    }

    [Fact]
    public async Task AnAsyncMethod_ShouldReturnEveryCaseWithoutACast()
    {
        static async Task<Outcome<Shard, NameTaken>> Rename(int shape)
        {
            await Task.Yield();
            return shape switch
            {
                0 => new Shard("Kessel"),
                1 => new NameTaken("Kessel"),
                2 => Invalid,
                3 => new[] { Invalid },
                4 => ImmutableArray.Create(Invalid),
                _ => new Failure(Invalid),
            };
        }

        Describe(await Rename(0)).ShouldBe("renamed to Kessel");
        Describe(await Rename(1)).ShouldBe("taken: Shard.NameTaken");
        for (var shape = 2; shape < 6; shape++)
            Describe(await Rename(shape)).ShouldBe("failed: Shard.Name");
    }

    [Fact]
    public void Map_ShouldMapTheValue_AndPassTheOtherCasesOnAsTheyAre()
    {
        Rename("Kessel").Map(shard => shard.Name.Length).Value.ShouldBe(6);
        Rename("taken").Map(shard => shard.Name.Length).Errors.ShouldHaveSingleItem().ShouldBeOfType<NameTaken>();
        Rename("").Map(shard => shard.Name.Length).Match(_ => "value", _ => "typed", failure => failure.Errors[0].Code)
            .ShouldBe("Shard.Name");
    }

    [Fact]
    public async Task Map_ShouldRunAsync_OnAnOutcomeAndOnItsTask()
    {
        (await Rename("Kessel").Map(shard => Task.FromResult(shard.Name))).Value.ShouldBe("Kessel");
        (await Task.FromResult(Rename("Kessel")).Map(shard => shard.Name)).Value.ShouldBe("Kessel");
        (await Task.FromResult(Rename("taken")).Map(shard => Task.FromResult(shard.Name))).IsFailure.ShouldBeTrue();
    }

    [Fact]
    public async Task Bind_ShouldRunTheNextStepOnASuccessOnly()
    {
        static Outcome<Shard, NameTaken> Again(Shard shard) => Rename(shard.Name + "-2");

        Rename("Kessel").Bind(Again).Value.Name.ShouldBe("Kessel-2");
        Describe(Rename("taken").Bind(Again)).ShouldBe("taken: Shard.NameTaken");
        Describe(Rename("").Bind(Again)).ShouldBe("failed: Shard.Name");
        (await Rename("Kessel").Bind(shard => Task.FromResult(Again(shard)))).Value.Name.ShouldBe("Kessel-2");
        (await Task.FromResult(Rename("Kessel")).Bind(Again)).Value.Name.ShouldBe("Kessel-2");
        Describe(await Task.FromResult(Rename("taken")).Bind(shard => Task.FromResult(Again(shard))))
            .ShouldBe("taken: Shard.NameTaken");
    }

    [Fact]
    public async Task Tap_ShouldRunOnASuccessOnly_AndAnswerTheSameOutcome()
    {
        var seen = 0;

        Rename("Kessel").Tap(_ => seen++).Value.Name.ShouldBe("Kessel");
        Rename("taken").Tap(_ => seen++).IsFailure.ShouldBeTrue();
        await Rename("Kessel").Tap(_ => { seen++; return Task.CompletedTask; });
        await Task.FromResult(Rename("Kessel")).Tap(_ => seen++);
        await Task.FromResult(Rename("")).Tap(_ => { seen++; return Task.CompletedTask; });

        seen.ShouldBe(3);
    }

    [Fact]
    public async Task Match_ShouldAnswerOnePerCase_SyncAndAsync()
    {
        static string Value(Shard shard) => shard.Name;
        static string Typed(NameTaken error) => error.Code;
        static string Failed(Failure failure) => failure.Errors[0].Code;

        Rename("Kessel").Match(Value, Typed, Failed).ShouldBe("Kessel");
        Rename("taken").Match(Value, Typed, Failed).ShouldBe("Shard.NameTaken");
        Rename("").Match(Value, Typed, Failed).ShouldBe("Shard.Name");
        (await Rename("taken").Match(
            shard => Task.FromResult(shard.Name),
            error => Task.FromResult(error.Code),
            failure => Task.FromResult(failure.Errors[0].Code))).ShouldBe("Shard.NameTaken");
        (await Task.FromResult(Rename("")).Match(Value, Typed, Failed)).ShouldBe("Shard.Name");
        (await Task.FromResult(Rename("Kessel")).Match(
            shard => Task.FromResult(shard.Name),
            error => Task.FromResult(error.Code),
            failure => Task.FromResult(failure.Errors[0].Code))).ShouldBe("Kessel");
    }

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
