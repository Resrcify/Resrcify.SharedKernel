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
