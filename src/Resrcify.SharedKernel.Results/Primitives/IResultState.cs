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

/// <summary>
/// A result type holding a <typeparamref name="TValue"/> on a success, for code generic over such results: a pipeline
/// behavior for every request answering a <c>Result&lt;Envelope&gt;</c> constrains its <c>TResponse</c> to
/// <c>IResultState&lt;TResponse, Envelope&gt;</c>, reads <see cref="Value"/> and answers <c>TResponse.FromValue(...)</c>
/// or <c>TResponse.FromFailure(...)</c>. The behavior keeps both type parameters, so it is still registered as an open
/// <c>IPipelineBehavior&lt;,&gt;</c>, and runs only for the requests whose response fits the constraint.
/// </summary>
/// <typeparam name="TSelf">The result type itself.</typeparam>
/// <typeparam name="TValue">The value a success holds.</typeparam>
public interface IResultState<TSelf, TValue>
    : IResultState<TSelf>
    where TSelf : IResultState<TSelf, TValue>
{
    /// <summary>The value of a success.</summary>
    /// <exception cref="System.InvalidOperationException">The result is a failure.</exception>
    TValue Value { get; }

    /// <summary>A successful <typeparamref name="TSelf"/> holding <paramref name="value"/>.</summary>
    static abstract TSelf FromValue(TValue value);
}
