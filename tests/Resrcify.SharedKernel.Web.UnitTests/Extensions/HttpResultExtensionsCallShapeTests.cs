using System;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Web.Extensions;
using Shouldly;
using Xunit;
using Results = Microsoft.AspNetCore.Http.Results;

// A namespace outside SharedKernel's, as a service's endpoints are: `Results` is ASP.NET Core's here, not the namespace
// Resrcify.SharedKernel.Results.
#pragma warning disable IDE0130
namespace Resrcify.Service.Endpoints;
#pragma warning restore IDE0130
#pragma warning disable IDE0200 // The lambdas are the call shapes under test.

/// <summary>
/// The ways the services' endpoints answer a result, each written as they write it. A plain <see cref="Result"/>
/// converts from an error array and a <see cref="Failure"/>, so every method taking one fits a function of the errors:
/// these calls compile only while that leaves exactly one <c>Match</c> and one <c>ToProblemDetails</c> the best fit.
/// </summary>
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class HttpResultExtensionsCallShapeTests
{
    private static readonly Error Missing = Error.NotFound("Thing.NotFound", "No such thing.");

    [Fact]
    public async Task TaskOfAValue_MatchedWithOkAndToProblemDetails()
    {
        var found = await Task.FromResult(Result.Success(5))
            .Match(Results.Ok, HttpResultExtensions.ToProblemDetails);
        var missing = await Task.FromResult(Result.Failure<int>(Missing))
            .Match(Results.Ok, HttpResultExtensions.ToProblemDetails);

        found.ShouldBeOfType<Ok<int>>().Value.ShouldBe(5);
        missing.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(StatusCodes.Status404NotFound);
    }

    [Fact]
    public async Task TaskWithoutAValue_MatchedWithNoContentAndToProblemDetails()
    {
        var done = await Task.FromResult(Result.Success())
            .Match(Results.NoContent, HttpResultExtensions.ToProblemDetails);
        var missing = await Task.FromResult(Result.Failure(Missing))
            .Match(Results.NoContent, HttpResultExtensions.ToProblemDetails);

        done.ShouldBeOfType<NoContent>();
        missing.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(StatusCodes.Status404NotFound);
    }

    [Fact]
    public async Task ARequestChain_MatchedWithALambdaAndToProblemDetails()
    {
        var actual = await Result
            .Create(new Query(5))
            .Ensure(query => query.Id > 0, Missing)
            .Bind(query => Send(query))
            .Match(
                value => value > 3
                    ? Results.Text("big", "text/markdown")
                    : Results.Text("small", "text/markdown"),
                HttpResultExtensions.ToProblemDetails);

        actual.ShouldBeOfType<ContentHttpResult>().ResponseContent.ShouldBe("big");
    }

    [Fact]
    public async Task ARequestChain_MatchedWithAFailureLambda()
    {
        var actual = await Result
            .Create(new Query(0))
            .Bind(query => Send(query))
            .Match(
                value => value switch
                {
                    > 3 => Results.Ok("big"),
                    _ => Results.Ok(value),
                },
                failure => HttpResultExtensions.ToProblemDetails(
                    failure));

        actual.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(StatusCodes.Status404NotFound);
    }

    [Fact]
    public async Task AUserIdMappedToACommand_MatchedWithOkAndToProblemDetails()
    {
        var actual = await Result.Success(Guid.Empty)
            .Map(userId => new Query(userId == Guid.Empty ? 4 : 0))
            .Bind(query => Send(query))
            .Match(Results.Ok, HttpResultExtensions.ToProblemDetails);

        actual.ShouldBeOfType<Ok<int>>().Value.ShouldBe(4);
    }

    [Fact]
    public async Task ACommandWithoutAValue_MatchedWithNoContentAndToProblemDetails()
    {
        var actual = await Result
            .Create(new Query(0))
            .Bind(query => Task.FromResult(query.Id > 0 ? Result.Success() : Result.Failure(Missing)))
            .Match(Results.NoContent, HttpResultExtensions.ToProblemDetails);

        actual.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(StatusCodes.Status404NotFound);
    }

    [Fact]
    public async Task APipelineBehavior_MatchedWithAsyncLambdasAndAMethodGroup()
    {
        var answered = await Task.FromResult(Result.Success(2))
            .Match(
                async value => await Task.FromResult(value * 2),
                async _ => await Task.FromResult(-1));
        var rebuilt = await Task.FromResult(Result.Failure<string>(Missing))
            .Match(
                Result.Create,
                _ => Result.Success("rebuilt"));

        answered.ShouldBe(4);
        rebuilt.Value.ShouldBe("rebuilt");
    }

    [Fact]
    public void AResultInHand_ToProblemDetails()
    {
        Result plain = Missing;
        Result<int> valued = Missing;

        plain.ToProblemDetails().ShouldBeOfType<ProblemHttpResult>();
        valued.ToProblemDetails().ShouldBeOfType<ProblemHttpResult>();
        HttpResultExtensions.ToProblemDetails(plain).ShouldBeOfType<ProblemHttpResult>();
        HttpResultExtensions.ToProblemDetails(valued).ShouldBeOfType<ProblemHttpResult>();
        HttpResultExtensions.ToProblemDetails(Missing).ShouldBeOfType<ProblemHttpResult>();
        Result.Failure(Missing).ToProblemDetails().ShouldBeOfType<ProblemHttpResult>();
        valued.Errors.ToProblemDetails().ShouldBeOfType<ProblemHttpResult>();
        new Failure(Missing).ToProblemDetails().ShouldBeOfType<ProblemHttpResult>();
    }

    [Fact]
    public void AResultInHand_MatchedWithOkAndToProblemDetails()
    {
        Result<int> missing = Missing;

        var actual = missing.Match(Results.Ok, HttpResultExtensions.ToProblemDetails);

        actual.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(StatusCodes.Status404NotFound);
    }

    [Fact]
    public async Task AnOutcome_MatchedWithOkAndToProblemDetailsForBothFailures()
    {
        Outcome<int, Taken> taken = new Taken();
        Outcome<int, Taken> missing = Missing;

        var typed = taken.Match(Results.Ok, HttpResultExtensions.ToProblemDetails, HttpResultExtensions.ToProblemDetails);
        var failed = await Task.FromResult(missing)
            .Match(Results.Ok, HttpResultExtensions.ToProblemDetails, HttpResultExtensions.ToProblemDetails);

        typed.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(StatusCodes.Status409Conflict);
        failed.ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        taken.ToProblemDetails().ShouldBeOfType<ProblemHttpResult>().StatusCode.ShouldBe(StatusCodes.Status409Conflict);
        HttpResultExtensions.ToProblemDetails(taken).ShouldBeOfType<ProblemHttpResult>();
    }

    [Fact]
    public void ErrorsInHand_ShouldAnswerTheSameProblemDetails_WhateverTheirShape()
    {
        ImmutableArray<Error> errors = [Missing];

        var fromErrors = (ProblemHttpResult)errors.ToProblemDetails();
        var fromResult = (ProblemHttpResult)Result.Failure(Missing).ToProblemDetails();
        var fromError = (ProblemHttpResult)Missing.ToProblemDetails();

        fromErrors.ProblemDetails.Status.ShouldBe(fromResult.ProblemDetails.Status);
        fromError.ProblemDetails.Title.ShouldBe(fromResult.ProblemDetails.Title);
        fromErrors.ProblemDetails.Type.ShouldBe(fromResult.ProblemDetails.Type);
        fromError.ProblemDetails.Status.ShouldBe(fromResult.ProblemDetails.Status);
    }

    private static Task<Result<int>> Send(Query query)
        => Task.FromResult(query.Id > 0 ? Result.Success(query.Id) : Result.Failure<int>(Missing));

    private sealed record Query(int Id);

    private sealed class Taken()
        : Error("Thing.Taken", "The name is taken.", ErrorType.Conflict);
}
