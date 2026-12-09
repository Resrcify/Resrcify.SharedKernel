using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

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
/// </remarks>
/// <typeparam name="TValue">The value a success holds.</typeparam>
/// <typeparam name="TError">The use case's own failure.</typeparam>
[Union]
public readonly struct Outcome<TValue, TError>
    : Outcome<TValue, TError>.IUnionMembers,
    IResultState<Outcome<TValue, TError>>,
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

    static Outcome<TValue, TError> IUnionMembers.Create(TValue value) => new(value, null, default, Case.Value);

    static Outcome<TValue, TError> IUnionMembers.Create(TError value) => FromError(value);

    static Outcome<TValue, TError> IUnionMembers.Create(Failure value) => FromFailure(value);

    /// <summary>A failed outcome with the failure's errors (not the typed error case).</summary>
    public static Outcome<TValue, TError> FromFailure(Failure failure) => new(default!, null, failure, Case.Failure);

    /// <summary>The typed error case.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="error"/> is <see langword="null"/>.</exception>
    public static Outcome<TValue, TError> FromError(TError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new(default!, error, default, Case.Error);
    }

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
