using System;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace Resrcify.SharedKernel.Results.Primitives;

/// <summary>
/// Makes a failed result of a type known only as a type parameter: <see cref="Result"/>, a <see cref="Result{TValue}"/>
/// or an <see cref="Outcome{TValue, TError}"/>. For code generic over the result type, such as a pipeline behavior that
/// short-circuits with its <c>TResponse</c>.
/// </summary>
/// <remarks>
/// A thin name over <see cref="IResultState{TSelf}.FromFailure"/>: no reflection, the compiler binds the result type's
/// own factory. Code that already constrains to <see cref="IResultState{TSelf}"/> can call <c>TResult.FromFailure</c>.
/// </remarks>
public static class ResultFactory
{
    /// <summary>A failed <typeparamref name="TResult"/> with <paramref name="errors"/>.</summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="errors"/> is empty or contains <see cref="Error.None"/> (as <see cref="Result.Failure(IReadOnlyList{Error})"/>).
    /// </exception>
    public static TResult Failure<TResult>(
        IReadOnlyList<Error> errors)
        where TResult : IResultState<TResult>
        => TResult.FromFailure(new Failure(errors));

    /// <summary>A failed <typeparamref name="TResult"/> with <paramref name="error"/>.</summary>
    /// <inheritdoc cref="Failure{TResult}(IReadOnlyList{Error})"/>
    public static TResult Failure<TResult>(
        Error error)
        where TResult : IResultState<TResult>
        => TResult.FromFailure(new Failure(ImmutableArray.Create(error)));
}
