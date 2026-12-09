using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using Resrcify.SharedKernel.Results.Serialization;

namespace Resrcify.SharedKernel.Results.Primitives;

/// <summary>
/// The result of a use case whose own failure the caller must handle by name: a union of the value, the use case's
/// typed error <typeparamref name="TError"/>, and a <see cref="Primitives.Failure"/> for everything else (validation,
/// persistence, a pipeline behavior's answer). A switch over it must name all three, or the build fails:
/// <c>outcome switch { TValue value =&gt; ..., TError error =&gt; ..., Failure failure =&gt; ... }</c>.
/// </summary>
/// <remarks>
/// <typeparamref name="TError"/> is an <see cref="Error"/> (a class derived from it), so it carries its
/// <see cref="ErrorType"/> and answers with problem details like any error. As an <see cref="IResultState"/> it is a
/// failure whose <see cref="Errors"/> hold the typed error alone, so the pipeline behaviors, logging and
/// <c>ToProblemDetails</c> treat it as any result. Its <see langword="default"/> is a failure with
/// <see cref="Error.Uninitialized"/>.
/// <para>
/// A value, the typed error, an <see cref="Error"/>, an error array or a <see cref="Primitives.Failure"/> converts to it,
/// so a handler returns any of them without a cast. An <see cref="Error"/> that is a <typeparamref name="TError"/> is
/// the typed error case whatever type it was held as; any other error, and every error array, is the failure case.
/// </para>
/// <para>
/// In JSON (a cache entry, an idempotency record, a message) it is written as the <see cref="Result{TValue}"/> it
/// converts to. Read back, a typed error is the failure case holding that error: the wire carries no error class.
/// </para>
/// </remarks>
/// <typeparam name="TValue">The value a success holds.</typeparam>
/// <typeparam name="TError">The use case's own failure.</typeparam>
[Union]
[JsonConverter(typeof(ResultJsonConverterFactory))]
public readonly struct Outcome<TValue, TError>
    : Outcome<TValue, TError>.IUnionMembers,
    IResultState<Outcome<TValue, TError>, TValue>,
    IEquatable<Outcome<TValue, TError>>
    where TError : Error
{
    /// <summary>The members the compiler matches an <see cref="Outcome{TValue, TError}"/> by.</summary>
    public interface IUnionMembers : IUnion
    {
        static abstract Outcome<TValue, TError> Create(TValue value);

        static abstract Outcome<TValue, TError> Create(TError value);

        static abstract Outcome<TValue, TError> Create(Failure value);

        bool HasValue { get; }

        bool TryGetValue([MaybeNullWhen(false)] out TValue value);

        bool TryGetValue([MaybeNullWhen(false)] out TError value);

        bool TryGetValue(out Failure value);
    }

    private enum Case : byte
    {
        Failure = 0,
        Value = 1,
        Error = 2,
    }

    private readonly TValue _value;
    private readonly TError? _error;
    private readonly Failure _failure;
    private readonly Case _case;

    private Outcome(TValue value, TError? error, Failure failure, Case @case)
    {
        _value = value;
        _error = error;
        _failure = failure;
        _case = @case;
    }

    public bool IsSuccess => _case == Case.Value;

    public bool IsFailure => _case != Case.Value;

    /// <summary>The value of a success.</summary>
    /// <exception cref="InvalidOperationException">The outcome is not a success.</exception>
    public TValue Value => _case == Case.Value
        ? _value
        : throw new InvalidOperationException("The value of a failed outcome can not be accessed.");

    /// <summary>The typed error alone on that case, the failure's errors on a failure, none on a success.</summary>
    public ImmutableArray<Error> Errors => _case switch
    {
        Case.Value => [],
        Case.Error => [_error!],
        _ => _failure.Errors,
    };

    object? IUnion.Value => _case switch
    {
        Case.Value => _value,
        Case.Error => _error,
        _ => _failure,
    };

    bool IUnionMembers.HasValue => true;

    bool IUnionMembers.TryGetValue([MaybeNullWhen(false)] out TValue value)
    {
        value = _value;
        return _case == Case.Value;
    }

    bool IUnionMembers.TryGetValue([MaybeNullWhen(false)] out TError value)
    {
        value = _error;
        return _case == Case.Error;
    }

    bool IUnionMembers.TryGetValue(out Failure value)
    {
        value = _failure;
        return _case == Case.Failure;
    }

    static Outcome<TValue, TError> IUnionMembers.Create(TValue value) => FromValue(value);

    static Outcome<TValue, TError> IUnionMembers.Create(TError value) => FromError(value);

    static Outcome<TValue, TError> IUnionMembers.Create(Failure value) => FromFailure(value);

    /// <summary>A success with <paramref name="value"/>, even a <see langword="null"/> one (what <c>Map</c> answers).</summary>
    internal static Outcome<TValue, TError> FromValue(TValue value) => new(value, null, default, Case.Value);

    static Outcome<TValue, TError> IResultState<Outcome<TValue, TError>, TValue>.FromValue(TValue value) => FromValue(value);

    /// <summary>The same typed error or failure, for an outcome of another value: what <c>Map</c> and <c>Bind</c> pass on.</summary>
    /// <exception cref="InvalidOperationException">The outcome is a success.</exception>
    internal Outcome<TOther, TError> PassOn<TOther>()
        => _case switch
        {
            Case.Error => Outcome<TOther, TError>.FromError(_error!),
            Case.Failure => Outcome<TOther, TError>.FromFailure(_failure),
            _ => throw new InvalidOperationException("A successful outcome has no failure to pass on."),
        };

    /// <summary>The answer of the function for the outcome's case (what <c>Match</c> answers).</summary>
    internal TOut Fold<TOut>(
        Func<TValue, TOut> onSuccess,
        Func<TError, TOut> onError,
        Func<Failure, TOut> onFailure)
        => _case switch
        {
            Case.Value => onSuccess(_value),
            Case.Error => onError(_error!),
            _ => onFailure(_failure),
        };

    /// <summary>A failed outcome with the failure's errors (not the typed error case).</summary>
    public static Outcome<TValue, TError> FromFailure(Failure failure) => new(default!, null, failure, Case.Failure);

    /// <summary>The typed error case.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="error"/> is <see langword="null"/>.</exception>
    public static Outcome<TValue, TError> FromError(TError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new(default!, error, default, Case.Error);
    }

    /// <summary>The value as a success, or a failure with <see cref="Error.NullValue"/> when it is <see langword="null"/>.</summary>
    public static implicit operator Outcome<TValue, TError>(TValue? value)
        => value is null
            ? FromFailure(new Failure(Error.NullValue))
            : new(value, null, default, Case.Value);

    /// <summary>The typed error case.</summary>
    public static implicit operator Outcome<TValue, TError>(TError error) => FromError(error);

    /// <summary>
    /// The typed error case when <paramref name="error"/> is a <typeparamref name="TError"/> (whatever type it was held
    /// as), else a failure with it.
    /// </summary>
    public static implicit operator Outcome<TValue, TError>(Error error)
        => error is TError typed
            ? FromError(typed)
            : FromFailure(new Failure(error));

    /// <summary>A failure with <paramref name="errors"/>, never the typed error case.</summary>
    public static implicit operator Outcome<TValue, TError>(Error[] errors) => FromFailure(new Failure(errors));

    /// <summary>A failure with <paramref name="errors"/>, never the typed error case: <c>return failed.Errors;</c>.</summary>
    public static implicit operator Outcome<TValue, TError>(ImmutableArray<Error> errors) => FromFailure(new Failure(errors));

    public static implicit operator Outcome<TValue, TError>(Failure failure) => FromFailure(failure);

    /// <summary>The outcome as a <see cref="Result{TValue}"/>: the typed error becomes a failure with it.</summary>
    public static implicit operator Result<TValue>(Outcome<TValue, TError> outcome)
        => outcome._case == Case.Value
            ? Result.Success(outcome._value)
            : Result<TValue>.FromFailure(new Failure(outcome.Errors));

    public static bool operator ==(Outcome<TValue, TError> left, Outcome<TValue, TError> right) => left.Equals(right);

    public static bool operator !=(Outcome<TValue, TError> left, Outcome<TValue, TError> right) => !left.Equals(right);

    public bool Equals(Outcome<TValue, TError> other)
        => _case == other._case
            && _case switch
            {
                Case.Value => EqualityComparer<TValue>.Default.Equals(_value, other._value),
                Case.Error => EqualityComparer<TError?>.Default.Equals(_error, other._error),
                _ => _failure.Equals(other._failure),
            };

    public override bool Equals(object? obj)
        => obj is Outcome<TValue, TError> other && Equals(other);

    public override int GetHashCode()
        => _case switch
        {
            Case.Value => HashCode.Combine(Case.Value, _value),
            Case.Error => HashCode.Combine(Case.Error, _error),
            _ => _failure.GetHashCode(),
        };

    public override string ToString()
        => _case switch
        {
            Case.Value => $"Success: {_value}",
            Case.Error => $"Error: {_error}",
            _ => $"Failure: {_failure}",
        };
}
