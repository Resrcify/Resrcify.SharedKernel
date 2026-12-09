using System;
using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Http;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Web.Endpoints;
using Resrcify.SharedKernel.Web.Exceptions;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Web.UnitTests.Endpoints;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class RequestErrorsTests
{
    [Fact]
    public void InvalidParameter_ShouldBeAValidationErrorCodedWithTheParameter()
    {
        var error = RequestErrors.InvalidParameter("warId");

        error.Code.ShouldBe("warId");
        error.Type.ShouldBe(ErrorType.Validation);
        error.Message.ShouldBe("The value of parameter \"warId\" is not valid.");
    }

    [Fact]
    public void InvalidParameter_ShouldBeWhatTheBinderAnswers_ForAValueThatFailedToBind()
    {
        var (bound, statusCode) = BindingFailure.Describe(
            new BadHttpRequestException("Failed to bind parameter \"Guid warId\" from \"not-a-guid\"."));

        RequestErrors.InvalidParameter("warId").ShouldBe(bound);
        statusCode.ShouldBe(StatusCodes.Status400BadRequest);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void InvalidParameter_ShouldRefuseABlankName(string name)
        => Should.Throw<ArgumentException>(() => RequestErrors.InvalidParameter(name));
}
