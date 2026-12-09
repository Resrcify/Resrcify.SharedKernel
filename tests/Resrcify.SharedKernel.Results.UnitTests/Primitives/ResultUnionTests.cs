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
public sealed class ResultUnionTests
{
    private static readonly Error NotFound = Error.NotFound("Shard.NotFound", "No such shard.");
    private static readonly Error Invalid = Error.Validation("Shard.Name", "The name is empty.");

    [Fact]
    public void Switch_ShouldMatchTheValue_WhenTheResultSucceeded()
        => Describe(Find(true)).ShouldBe("found 7");

    [Fact]
    public void Switch_ShouldMatchTheFailure_WhenTheResultFailed()
        => Describe(Find(false)).ShouldBe("failed with Shard.NotFound");

    [Fact]
    public void Switch_ShouldMatchSuccessOrFailure_ForAResultWithoutAValue()
    {
        Result succeeded = Result.Success();
        Result failed = Invalid;

        Describe(succeeded).ShouldBe("done");
        Describe(failed).ShouldBe("1 error(s)");
    }

    [Fact]
    public void ReturningAnError_ShouldNeedNoCast_ForAResultWithAValue()
    {
        var result = Find(false);

        result.IsFailure.ShouldBeTrue();
        result.Errors.ShouldBe([NotFound]);
    }

    [Fact]
    public void ReturningTheErrorsOfAnotherResult_ShouldAnswerWithAllOfThem()
    {
        var failed = Result.Failure<string>([NotFound, Invalid]);

        static Result<int> Forward(Result<string> failed) => failed.Errors;

        Forward(failed).Errors.ShouldBe([NotFound, Invalid]);
    }

    [Fact]
    public void Default_ShouldBeAFailureWithUninitialized_NotASuccess()
    {
        Result<int> value = default;
        Result plain = default;

        value.IsFailure.ShouldBeTrue();
        value.Errors.ShouldBe([Error.Uninitialized]);
        plain.IsFailure.ShouldBeTrue();
        Describe(value).ShouldBe("failed with Error.Uninitialized");
    }

    [Fact]
    public void Failure_ShouldMatchAListPattern_OnItsErrors()
    {
        Result<int> result = Result.Failure<int>([Invalid, NotFound]);

        var first = result switch
        {
            int => "none",
            Failure { Errors: [var head, ..] } => head.Code,
            Failure => "empty",
        };

        first.ShouldBe("Shard.Name");
    }

    [Fact]
    public void ConversionToAPlainResult_ShouldKeepTheFailure()
    {
        Result plain = Result.Failure<int>([Invalid, NotFound]);
        Result success = Result.Success(3);

        plain.Errors.ShouldBe([Invalid, NotFound]);
        success.IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void Equality_ShouldCompareTheValueOrTheErrors()
    {
        Result.Success(3).ShouldBe(Result.Success(3));
        Result.Success(3).ShouldNotBe(Result.Success(4));
        Result.Failure<int>([Invalid, NotFound]).ShouldBe(Result.Failure<int>([Invalid, NotFound]));
        Result.Failure<int>([Invalid, NotFound]).ShouldNotBe(Result.Failure<int>([NotFound, Invalid]));
        Result.Success().ShouldBe(Result.Success());
    }

    [Fact]
    public void NullValue_ShouldConvertToAFailureWithNullValue()
    {
        string? missing = null;
        Result<string> result = missing;

        result.Errors.ShouldBe([Error.NullValue]);
    }

    [Fact]
    public void FromFailure_ShouldMakeAFailure_OfAnyResultType()
    {
        static TResult Fail<TResult>(ImmutableArray<Error> errors)
            where TResult : IResultState<TResult>
            => TResult.FromFailure(new Failure(errors));

        Fail<Result>([Invalid]).Errors.ShouldBe([Invalid]);
        Fail<Result<int>>([Invalid, NotFound]).Errors.ShouldBe([Invalid, NotFound]);
    }

    // Each of these methods returns its failure without a cast or a factory: the conversions compile, or the test
    // project doesn't build.
    [Fact]
    public void AResultWithoutAValue_ShouldTakeEveryFailureShapeWithoutACast()
    {
        static Result FromError() => Invalid;
        static Result FromErrorArray() => new[] { Invalid, NotFound };
        static Result FromImmutableArray() => Result.Failure<int>([Invalid, NotFound]).Errors;
        static Result FromFailure() => new Failure(Invalid);
        static Result FromSuccess() => default(Success);

        FromError().Errors.ShouldBe([Invalid]);
        FromErrorArray().Errors.ShouldBe([Invalid, NotFound]);
        FromImmutableArray().Errors.ShouldBe([Invalid, NotFound]);
        FromFailure().Errors.ShouldBe([Invalid]);
        FromSuccess().IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void AResultWithAValue_ShouldTakeTheValueAndEveryFailureShapeWithoutACast()
    {
        static Result<int> FromValue() => 7;
        static Result<int> FromError() => Invalid;
        static Result<int> FromErrorArray() => new[] { Invalid, NotFound };
        static Result<int> FromImmutableArray() => Result.Failure<string>([Invalid, NotFound]).Errors;
        static Result<int> FromFailure() => new Failure(Invalid);

        FromValue().Value.ShouldBe(7);
        FromError().Errors.ShouldBe([Invalid]);
        FromErrorArray().Errors.ShouldBe([Invalid, NotFound]);
        FromImmutableArray().Errors.ShouldBe([Invalid, NotFound]);
        FromFailure().Errors.ShouldBe([Invalid]);
    }

    [Fact]
    public async System.Threading.Tasks.Task AnAsyncMethod_ShouldReturnEveryFailureShapeWithoutACast()
    {
        static async System.Threading.Tasks.Task<Result> Plain(int shape)
        {
            await System.Threading.Tasks.Task.Yield();
            return shape switch
            {
                0 => Invalid,
                1 => new[] { Invalid },
                2 => ImmutableArray.Create(Invalid),
                _ => new Failure(Invalid),
            };
        }

        for (var shape = 0; shape < 4; shape++)
            (await Plain(shape)).Errors.ShouldBe([Invalid]);
    }

    private static Result<int> Find(bool exists)
    {
        if (!exists)
            return NotFound;

        return 7;
    }

    private static string Describe(Result<int> result)
        => result switch
        {
            int value => $"found {value}",
            Failure failure => $"failed with {failure.Errors[0].Code}",
        };

    private static string Describe(Result result)
        => result switch
        {
            Success => "done",
            Failure failure => $"{failure.Errors.Length} error(s)",
        };
}
