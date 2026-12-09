using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Resrcify.SharedKernel.Results.Primitives;

namespace Resrcify.SharedKernel.Web.Extensions;

/// <summary>Turns a <see cref="Result"/> into an HTTP response: problem details for a failure.</summary>
public static class HttpResultExtensions
{
    /// <summary>Problem details for a failed <see cref="Result{TValue}"/> or <see cref="Outcome{TValue, TError}"/>, as for a <see cref="Result"/>.</summary>
    /// <exception cref="InvalidOperationException">The result is a success.</exception>
    public static IResult ToProblemDetails<TResult>(
        this TResult result)
        where TResult : IResultState
        => result.IsSuccess
            ? throw new InvalidOperationException("Successful result should not be converted to problem details.")
            : Result.Failure(result.Errors).ToProblemDetails();

    /// <summary>Problem details for a result's failure case.</summary>
    public static IResult ToProblemDetails(
        this Failure failure)
        => Result.Failure(failure.Errors).ToProblemDetails();

    /// <summary>Problem details for a failure with <paramref name="errors"/>: what <c>Match</c> hands its failure over as.</summary>
    /// <exception cref="ArgumentException"><paramref name="errors"/> is empty.</exception>
    public static IResult ToProblemDetails(
        this ImmutableArray<Error> errors)
        => Result.Failure(errors).ToProblemDetails();

    /// <summary>Problem details for a failure with <paramref name="error"/> alone, e.g. an <see cref="Outcome{TValue, TError}"/>'s typed error.</summary>
    public static IResult ToProblemDetails(
        this Error error)
        => Result.Failure(error).ToProblemDetails();

    [SuppressMessage(
        "Globalization",
        "CA1308:Normalize strings to uppercase",
        Justification = "Lowercase needed for consistent JSON keys")]
    public static IResult ToProblemDetails(
        this Result result)
    {
        var errors = result.Errors.ToArray();

        if (errors.Length == 0)
            errors = [Error.None];

        var dominantType = GetDominantErrorType(
            errors);

        return result switch
        {
            { IsSuccess: true } => throw new InvalidOperationException(
                "Successful result should not be converted to problem details."),
            _ => Microsoft.AspNetCore.Http.Results.Problem(
                statusCode: ErrorTypes.ToHttpStatus(dominantType),
                title: GetTitle(dominantType),
                type: GetType(dominantType),
                extensions: new Dictionary<string, object?>
                {
                    { nameof(result.Errors).ToLowerInvariant(), result.Errors }
                })
        };
    }
    private static readonly ErrorType[] severityOrder =
    [
        ErrorType.Failure,
        ErrorType.ExternalFailure,
        ErrorType.Timeout,
        ErrorType.Forbidden,
        ErrorType.Unauthorized,
        ErrorType.Conflict,
        ErrorType.Unprocessable,
        ErrorType.Validation,
        ErrorType.NotFound,
        ErrorType.RateLimit
    ];
    private static ErrorType GetDominantErrorType(
        Error[] errors)
        => errors
            .Select(e => e.Type)
            .OrderBy(t => Array.IndexOf(severityOrder, t))
            .FirstOrDefault(ErrorType.Failure);

    internal static string GetType(ErrorType errorType)
        => errorType switch
        {
            ErrorType.Validation => "https://datatracker.ietf.org/doc/html/rfc7231#section-6.5.1",
            ErrorType.Unauthorized => "https://datatracker.ietf.org/doc/html/rfc7235#section-3.1",
            ErrorType.Forbidden => "https://datatracker.ietf.org/doc/html/rfc7231#section-6.5.3",
            ErrorType.NotFound => "https://datatracker.ietf.org/doc/html/rfc7231#section-6.5.4",
            ErrorType.Conflict => "https://datatracker.ietf.org/doc/html/rfc7231#section-6.5.8",
            ErrorType.Unprocessable => "https://datatracker.ietf.org/doc/html/rfc9110#section-15.5.21",
            ErrorType.Timeout => "https://datatracker.ietf.org/doc/html/rfc7231#section-6.6.5",
            ErrorType.RateLimit => "https://datatracker.ietf.org/doc/html/rfc6585#section-4",
            ErrorType.ExternalFailure => "https://datatracker.ietf.org/doc/html/rfc7231#section-6.6.3",
            ErrorType.Failure => "https://datatracker.ietf.org/doc/html/rfc7231#section-6.6.1",
            _ => "https://datatracker.ietf.org/doc/html/rfc7231#section-6.6.1"
        };

    internal static string GetTitle(
        ErrorType errorType)
        => errorType switch
        {
            ErrorType.Validation => "Bad Request",
            ErrorType.Unauthorized => "Unauthorized",
            ErrorType.Forbidden => "Forbidden",
            ErrorType.NotFound => "Not Found",
            ErrorType.Conflict => "Conflict",
            ErrorType.Unprocessable => "Unprocessable Content",
            ErrorType.Timeout => "Gateway Timeout",
            ErrorType.RateLimit => "Too Many Requests",
            ErrorType.ExternalFailure => "Bad Gateway",
            ErrorType.Failure => "Internal Server Error",
            _ => "Internal Server Error"
        };
    public static async Task<IResult> Match(
        this Task<Result> resultTask,
        Func<IResult> onSuccess,
        Func<Result, IResult> onFailure)
    {
        var result = await resultTask;
        return result.IsSuccess
            ? onSuccess()
            : onFailure(result);
    }

    /// <summary>
    /// The answer of a <see cref="Result{TValue}"/>'s task: <paramref name="onSuccess"/> with its value, or
    /// <paramref name="onFailure"/> with its errors, e.g. <c>.Match(Results.Ok, HttpResultExtensions.ToProblemDetails)</c>.
    /// </summary>
    /// <remarks>
    /// The failure is handed over as its errors, the same type the Results package's <c>Match</c> hands over, so the
    /// two never compete for a call: this one, typed <see cref="IResult"/>, is the more specific and wins.
    /// </remarks>
    public static async Task<IResult> Match<TIn>(
        this Task<Result<TIn>> resultTask,
        Func<TIn, IResult> onSuccess,
        Func<ImmutableArray<Error>, IResult> onFailure)
    {
        var result = await resultTask;
        return result.IsSuccess
            ? onSuccess(result.Value)
            : onFailure(result.Errors);
    }
}
