using System;
using System.Diagnostics.CodeAnalysis;
using Resrcify.SharedKernel.Results.Primitives;
using Shouldly;
using Xunit;


namespace Resrcify.SharedKernel.Results.UnitTests.Primitives;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public class ResultTTests
{
    [Fact]
    public void ImplicitConversionFromErrors_ShouldAnswerWithTheSameFailure_ForAnotherValueType()
    {
        var failed = Result.Failure<string>([Error.NullValue, Error.EmptyInput]);

        static Result<int> Forward(Result<string> failed) => failed.Errors;
        var result = Forward(failed);

        result.IsFailure.ShouldBeTrue();
        result.Errors.ShouldBe([Error.NullValue, Error.EmptyInput]);
    }

}
