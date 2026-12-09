using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using Resrcify.SharedKernel.Results.Serialization;

namespace Resrcify.SharedKernel.Results.Primitives;

/// <summary>
/// The result of an operation that answers a <typeparamref name="TValue"/>: a union of the value and a
/// <see cref="Primitives.Failure"/>. Read it by its state (<see cref="IsSuccess"/>, <see cref="Value"/>,
/// <see cref="Errors"/>) or match it, which the compiler checks for every case:
/// <c>result switch { TValue value =&gt; ..., Failure failure =&gt; ... }</c>.
/// </summary>
/// <remarks>
/// A struct holding the value unboxed: a success costs no allocation, a failure only its error array. Its
/// <see langword="default"/> is a failure with <see cref="Error.Uninitialized"/>.
/// <para>
/// A value converts to a success (a <see langword="null"/> one to a failure with <see cref="Error.NullValue"/>), and an
/// <see cref="Error"/>, an error array or a <see cref="Primitives.Failure"/> to a failure, so <c>return value;</c> and
/// <c>return SomeErrors.NotFound;</c> both compile in a method returning it.
/// </para>
/// </remarks>
/// <typeparam name="TValue">The value a success holds.</typeparam>
[Union]
[JsonConverter(typeof(ResultJsonConverterFactory))]
public readonly struct Result<TValue>
    : Result<TValue>.IUnionMembers,
    IResultState<Result<TValue>, TValue>,
    IEquatable<Result<TValue>>
{
    /// <summary>The members the compiler matches a <see cref="Result{TValue}"/> by; call the result's own members instead.</summary>
    public interface IUnionMembers : IUnion
    {
        static abstract Result<TValue> Create(TValue value);

        static abstract Result<TValue> Create(Failure value);

        bool HasValue { get; }

        bool TryGetValue([MaybeNullWhen(false)] out TValue value);

        bool TryGetValue(out Failure value);
    }

    private readonly TValue _value;
    private readonly Failure _failure;

    private Result(TValue value)
    {
        _value = value;
        _failure = default;
        IsSuccess = true;
    }

    private Result(Failure failure)
    {
        _value = default!;
        _failure = failure;
        IsSuccess = false;
    }

    public bool IsSuccess { get; }

    public bool IsFailure => !IsSuccess;

    /// <summary>The value of a success.</summary>
    /// <exception cref="InvalidOperationException">The result is a failure.</exception>
    public TValue Value => IsSuccess
        ? _value
        : throw new InvalidOperationException(
            "The value of a failure result can not be accessed.");

    /// <summary>Why the result failed: at least one error on a failure, none on a success.</summary>
    public ImmutableArray<Error> Errors => IsSuccess ? [] : _failure.Errors;

    object? IUnion.Value => IsSuccess ? _value : _failure;

    bool IUnionMembers.HasValue => true;

    bool IUnionMembers.TryGetValue([MaybeNullWhen(false)] out TValue value)
    {
        value = _value;
        return IsSuccess;
    }

    bool IUnionMembers.TryGetValue(out Failure value)
    {
        value = _failure;
        return !IsSuccess;
    }

    static Result<TValue> IUnionMembers.Create(TValue value) => FromValue(value);

    static Result<TValue> IUnionMembers.Create(Failure value) => new(value);

    /// <summary>A failed result with the failure's errors.</summary>
    public static Result<TValue> FromFailure(Failure failure) => new(failure);

    /// <summary>A success with <paramref name="value"/>, even a <see langword="null"/> one (as <c>Result.Success(value)</c>).</summary>
    internal static Result<TValue> FromValue(TValue value) => new(value);

    static Result<TValue> IResultState<Result<TValue>, TValue>.FromValue(TValue value) => new(value);

    /// <summary>The value as a success, or a failure with <see cref="Error.NullValue"/> when it is <see langword="null"/>.</summary>
    public static implicit operator Result<TValue>(
        TValue? value)
        => value is null
            ? new(new Failure(Error.NullValue))
            : new(value);

    public static implicit operator Result<TValue>(
        Failure failure)
        => new(failure);

    public static implicit operator Result<TValue>(
        Error error)
        => new(new Failure(error));

    public static implicit operator Result<TValue>(
        Error[] errors)
        => new(new Failure(errors));

    public static implicit operator Result<TValue>(
        ImmutableArray<Error> errors)
        => new(new Failure(errors));

    /// <summary>The result without its value: a success, or the same failure.</summary>
    public static implicit operator Result(
        Result<TValue> result)
        => result.IsSuccess
            ? Result.Success()
            : result._failure;

    public static bool operator ==(Result<TValue> left, Result<TValue> right) => left.Equals(right);

    public static bool operator !=(Result<TValue> left, Result<TValue> right) => !left.Equals(right);

    public bool Equals(Result<TValue> other)
        => IsSuccess == other.IsSuccess
            && (IsSuccess
                ? EqualityComparer<TValue>.Default.Equals(_value, other._value)
                : _failure.Equals(other._failure));

    public override bool Equals(object? obj)
        => obj is Result<TValue> other && Equals(other);

    public override int GetHashCode()
        => IsSuccess
            ? HashCode.Combine(true, _value)
            : _failure.GetHashCode();

    public override string ToString()
        => IsSuccess ? $"Success: {_value}" : $"Failure: {_failure}";
}
