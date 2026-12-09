using System.Collections.Immutable;

namespace Resrcify.SharedKernel.Results.Primitives;

/// <summary>
/// What every result answers, whatever its value: whether it succeeded, and why not. <see cref="Result"/>,
/// <see cref="Result{TValue}"/> and <see cref="Outcome{TValue, TError}"/> implement it, so code that only reads the
/// state (logging, diagnostics) takes any of them.
/// </summary>
public interface IResultState
{
    bool IsSuccess { get; }

    bool IsFailure { get; }

    /// <summary>Why the result failed: at least one error on a failure, none on a success.</summary>
    ImmutableArray<Error> Errors { get; }
}

/// <summary>
/// A result type code generic over its results can make a failure of: a pipeline behavior that short-circuits with its
/// <c>TResponse</c> constrains it to <c>IResultState&lt;TResponse&gt;</c> and answers <c>TResponse.FromFailure(errors)</c>.
/// </summary>
/// <typeparam name="TSelf">The result type itself.</typeparam>
public interface IResultState<TSelf>
    : IResultState
    where TSelf : IResultState<TSelf>
{
    /// <summary>A failed <typeparamref name="TSelf"/> with the failure's errors.</summary>
    static abstract TSelf FromFailure(Failure failure);
}
