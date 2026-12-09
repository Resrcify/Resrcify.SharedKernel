using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using Resrcify.SharedKernel.Results.Serialization;

namespace Resrcify.SharedKernel.Results.Primitives;

/// <summary>
/// The result of an operation that answers no value: a union of <see cref="Primitives.Success"/> and
/// <see cref="Primitives.Failure"/>. Read it by its state (<see cref="IsSuccess"/>, <see cref="Errors"/>) or match it,
/// which the compiler checks for every case: <c>result switch { Success =&gt; ..., Failure failure =&gt; ... }</c>.
/// </summary>
/// <remarks>
/// A struct: a success costs no allocation, a failure only its error array. Its <see langword="default"/> is a failure
/// with <see cref="Error.Uninitialized"/>, so a result nobody made never passes for a success.
/// </remarks>
[Union]
[JsonConverter(typeof(ResultJsonConverterFactory))]
public readonly struct Result
    : Result.IUnionMembers,
    IResultState<Result>,
    IEquatable<Result>
{
    /// <summary>The members the compiler matches a <see cref="Result"/> by; call the result's own members instead.</summary>
    public interface IUnionMembers : IUnion
    {
        static abstract Result Create(Success value);

        static abstract Result Create(Failure value);

        bool HasValue { get; }

        bool TryGetValue(out Success value);

        bool TryGetValue(out Failure value);
    }

    private static readonly Error[] EmptyErrors = [];

    private readonly Failure _failure;

    private Result(bool isSuccess, Failure failure)
    {
        IsSuccess = isSuccess;
        _failure = failure;
    }

    public bool IsSuccess { get; }

    public bool IsFailure => !IsSuccess;

    /// <summary>Why the result failed: at least one error on a failure, none on a success.</summary>
    /// <remarks>
    /// Immutable, and a concrete type so it converts: <c>return failed.Errors;</c> answers with a failure from a method
    /// returning <see cref="Result{TValue}"/>. Not to a plain <see cref="Result"/> or a <see cref="Primitives.Failure"/>: a
    /// conversion to either makes every method taking one fit a function of the errors, so <c>Match(Results.Ok,
    /// HttpResultExtensions.ToProblemDetails)</c> turns ambiguous. <c>Result.Failure(failed.Errors)</c> does that.
    /// </remarks>
    public ImmutableArray<Error> Errors => IsSuccess ? [] : _failure.Errors;

    object? IUnion.Value => IsSuccess ? default(Success) : _failure;

    bool IUnionMembers.HasValue => true;

    bool IUnionMembers.TryGetValue(out Success value)
    {
        value = default;
        return IsSuccess;
    }

    bool IUnionMembers.TryGetValue(out Failure value)
    {
        value = _failure;
        return !IsSuccess;
    }

    static Result IUnionMembers.Create(Success value) => Success();

    static Result IUnionMembers.Create(Failure value) => new(false, value);

    static Result IResultState<Result>.FromFailure(Failure failure) => new(false, failure);

    public static implicit operator Result(Success _) => Success();

    public static implicit operator Result(Failure failure) => new(false, failure);

    public static implicit operator Result(Error error) => new(false, new Failure(error));

    public static bool operator ==(Result left, Result right) => left.Equals(right);

    public static bool operator !=(Result left, Result right) => !left.Equals(right);

    public bool Equals(Result other)
        => IsSuccess == other.IsSuccess
            && (IsSuccess || _failure.Equals(other._failure));

    public override bool Equals(object? obj)
        => obj is Result other && Equals(other);

    public override int GetHashCode()
        => IsSuccess ? 1 : _failure.GetHashCode();

    public override string ToString()
        => IsSuccess ? "Success" : $"Failure: {_failure}";

    public static Result Success() => new(true, default);

    public static Result<TValue> Success<TValue>(
        TValue value)
        => Result<TValue>.FromValue(value);

    public static Result Failure(
        Error error)
        => new(
            false,
            new Failure(error));

    public static Result Failure(
        IReadOnlyList<Error> errors)
        => new(
            false,
            new Failure(errors));

    public static Result<TValue> Failure<TValue>(
        Error error)
        => Result<TValue>.FromFailure(new Failure(error));

    public static Result<TValue> Failure<TValue>(
        IReadOnlyList<Error> errors)
        => Result<TValue>.FromFailure(new Failure(errors));

    public static Result<TValue> Create<TValue>(
        TValue? value)
        => value is not null
            ? Success(value)
            : Failure<TValue>(Error.NullValue);

    public static Result<T> Ensure<T>(
        T value,
        Func<T, bool> predicate,
        Error error)
    {
        if (predicate is null)
            return Failure<T>(Error.NullValue);

        return predicate(value)
            ? Success(value)
            : Failure<T>(error);
    }

    public static Result<T> Ensure<T>(
        T value,
        params (Func<T, bool> predicate, Error error)[]? functions)
    {
        if (functions is null)
            return Failure<T>(Error.NullValue);

        if (functions.Length == 0)
            return Failure<T>(Error.EmptyInput);

        List<Error>? failures = null;
        HashSet<Error>? seen = null;

        foreach (var (predicate, error) in functions)
        {
            if (predicate is null)
                continue;

            if (predicate(value))
                continue;

            AddUniqueError(error, ref failures, ref seen);
        }

        return failures is null
            ? Success(value)
            : Failure<T>(CreateErrorsArray(failures));
    }

    public static Result<T> Combine<T>(
        params Result<T>[]? results)
    {
        if (results is null)
            return Failure<T>(Error.NullValue);

        if (results.Length == 0)
            return Failure<T>(Error.EmptyInput);

        var failures = CollectFailures<Result<T>>(results);

        return failures.Length > 0
                ? Failure<T>(failures)
                : Success(results[0].Value);
    }

    public static Result<TValue> Combine<TValue>(
        Func<TValue>? successValueFactory,
        params Result[]? results)
    {
        if (successValueFactory is null || results is null)
            return Failure<TValue>(Error.NullValue);

        if (results.Length == 0)
            return Failure<TValue>(Error.EmptyInput);

        var failures = CollectFailures(results);

        return failures.Length > 0
            ? Failure<TValue>(failures)
            : CreateSuccessFromFactory(successValueFactory);
    }

    public static Result Combine(
        params Result[]? results)
    {
        if (results is null)
            return Failure(Error.NullValue);

        if (results.Length == 0)
            return Failure(Error.EmptyInput);

        var failures = CollectFailures(results);

        return failures.Length > 0
            ? Failure(failures)
            : Success();
    }

    public static Result<(T1, T2)> Combine<T1, T2>(
        Result<T1> result1,
        Result<T2> result2)
    {
        var failures = CollectFailures(
            result1,
            result2);

        return failures.Length > 0
            ? Failure<(T1, T2)>(failures)
            : Success((result1.Value, result2.Value));
    }

    public static Result<(T1, T2, T3)> Combine<T1, T2, T3>(
        Result<T1> result1,
        Result<T2> result2,
        Result<T3> result3)
    {
        var failures = CollectFailures(
            result1,
            result2,
            result3);

        return failures.Length > 0
            ? Failure<(T1, T2, T3)>(failures)
            : Success((result1.Value, result2.Value, result3.Value));
    }

    public static Result<(T1, T2, T3, T4)> Combine<T1, T2, T3, T4>(
        Result<T1> result1,
        Result<T2> result2,
        Result<T3> result3,
        Result<T4> result4)
    {
        var failures = CollectFailures(
            result1,
            result2,
            result3,
            result4);

        return failures.Length > 0
            ? Failure<(T1, T2, T3, T4)>(failures)
            : Success((result1.Value, result2.Value, result3.Value, result4.Value));
    }

    public static Result<(T1, T2, T3, T4, T5)> Combine<T1, T2, T3, T4, T5>(
        Result<T1> result1,
        Result<T2> result2,
        Result<T3> result3,
        Result<T4> result4,
        Result<T5> result5)
    {
        var failures = CollectFailures(
            result1,
            result2,
            result3,
            result4,
            result5);

        return failures.Length > 0
            ? Failure<(T1, T2, T3, T4, T5)>(failures)
            : Success((result1.Value, result2.Value, result3.Value, result4.Value, result5.Value));
    }

    public static Result<(T1, T2, T3, T4, T5, T6)> Combine<T1, T2, T3, T4, T5, T6>(
        Result<T1> result1,
        Result<T2> result2,
        Result<T3> result3,
        Result<T4> result4,
        Result<T5> result5,
        Result<T6> result6)
    {
        var failures = CollectFailures(
            result1,
            result2,
            result3,
            result4,
            result5,
            result6);

        return failures.Length > 0
            ? Failure<(T1, T2, T3, T4, T5, T6)>(failures)
            : Success((result1.Value, result2.Value, result3.Value, result4.Value, result5.Value, result6.Value));
    }

    public static Result<(T1, T2, T3, T4, T5, T6, T7)> Combine<T1, T2, T3, T4, T5, T6, T7>(
        Result<T1> result1,
        Result<T2> result2,
        Result<T3> result3,
        Result<T4> result4,
        Result<T5> result5,
        Result<T6> result6,
        Result<T7> result7)
    {
        var failures = CollectFailures(
            result1,
            result2,
            result3,
            result4,
            result5,
            result6,
            result7);

        return failures.Length > 0
            ? Failure<(T1, T2, T3, T4, T5, T6, T7)>(failures)
            : Success((result1.Value, result2.Value, result3.Value, result4.Value, result5.Value, result6.Value, result7.Value));
    }

    public static Result<(T1, T2, T3, T4, T5, T6, T7, T8)> Combine<T1, T2, T3, T4, T5, T6, T7, T8>(
        Result<T1> result1,
        Result<T2> result2,
        Result<T3> result3,
        Result<T4> result4,
        Result<T5> result5,
        Result<T6> result6,
        Result<T7> result7,
        Result<T8> result8)
    {
        var failures = CollectFailures(
            result1,
            result2,
            result3,
            result4,
            result5,
            result6,
            result7,
            result8);

        return failures.Length > 0
            ? Failure<(T1, T2, T3, T4, T5, T6, T7, T8)>(failures)
            : Success((result1.Value, result2.Value, result3.Value, result4.Value, result5.Value, result6.Value, result7.Value, result8.Value));
    }

    public static Result<(T1, T2, T3, T4, T5, T6, T7, T8, T9)> Combine<T1, T2, T3, T4, T5, T6, T7, T8, T9>(
        Result<T1> result1,
        Result<T2> result2,
        Result<T3> result3,
        Result<T4> result4,
        Result<T5> result5,
        Result<T6> result6,
        Result<T7> result7,
        Result<T8> result8,
        Result<T9> result9)
    {
        var failures = CollectFailures(
            result1,
            result2,
            result3,
            result4,
            result5,
            result6,
            result7,
            result8,
            result9);

        return failures.Length > 0
            ? Failure<(T1, T2, T3, T4, T5, T6, T7, T8, T9)>(failures)
            : Success((result1.Value, result2.Value, result3.Value, result4.Value, result5.Value, result6.Value, result7.Value, result8.Value, result9.Value));
    }

    public static Result<(T1, T2, T3, T4, T5, T6, T7, T8, T9, T10)> Combine<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>(
        Result<T1> result1,
        Result<T2> result2,
        Result<T3> result3,
        Result<T4> result4,
        Result<T5> result5,
        Result<T6> result6,
        Result<T7> result7,
        Result<T8> result8,
        Result<T9> result9,
        Result<T10> result10)
    {
        var failures = CollectFailures(
            result1,
            result2,
            result3,
            result4,
            result5,
            result6,
            result7,
            result8,
            result9,
            result10);

        return failures.Length > 0
            ? Failure<(T1, T2, T3, T4, T5, T6, T7, T8, T9, T10)>(failures)
            : Success((result1.Value, result2.Value, result3.Value, result4.Value, result5.Value, result6.Value, result7.Value, result8.Value, result9.Value, result10.Value));
    }

    public static Result<(T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11)> Combine<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>(
        Result<T1> result1,
        Result<T2> result2,
        Result<T3> result3,
        Result<T4> result4,
        Result<T5> result5,
        Result<T6> result6,
        Result<T7> result7,
        Result<T8> result8,
        Result<T9> result9,
        Result<T10> result10,
        Result<T11> result11)
    {
        var failures = CollectFailures(
            result1,
            result2,
            result3,
            result4,
            result5,
            result6,
            result7,
            result8,
            result9,
            result10,
            result11);

        return failures.Length > 0
            ? Failure<(T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11)>(failures)
            : Success((result1.Value, result2.Value, result3.Value, result4.Value, result5.Value, result6.Value, result7.Value, result8.Value, result9.Value, result10.Value, result11.Value));
    }

    public static Result<(T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12)> Combine<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>(
        Result<T1> result1,
        Result<T2> result2,
        Result<T3> result3,
        Result<T4> result4,
        Result<T5> result5,
        Result<T6> result6,
        Result<T7> result7,
        Result<T8> result8,
        Result<T9> result9,
        Result<T10> result10,
        Result<T11> result11,
        Result<T12> result12)
    {
        var failures = CollectFailures(
            result1,
            result2,
            result3,
            result4,
            result5,
            result6,
            result7,
            result8,
            result9,
            result10,
            result11,
            result12);

        return failures.Length > 0
            ? Failure<(T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12)>(failures)
            : Success((result1.Value, result2.Value, result3.Value, result4.Value, result5.Value, result6.Value, result7.Value, result8.Value, result9.Value, result10.Value, result11.Value, result12.Value));
    }

    public static Result<(T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13)> Combine<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>(
        Result<T1> result1,
        Result<T2> result2,
        Result<T3> result3,
        Result<T4> result4,
        Result<T5> result5,
        Result<T6> result6,
        Result<T7> result7,
        Result<T8> result8,
        Result<T9> result9,
        Result<T10> result10,
        Result<T11> result11,
        Result<T12> result12,
        Result<T13> result13)
    {
        var failures = CollectFailures(
            result1,
            result2,
            result3,
            result4,
            result5,
            result6,
            result7,
            result8,
            result9,
            result10,
            result11,
            result12,
            result13);

        return failures.Length > 0
            ? Failure<(T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13)>(failures)
            : Success((result1.Value, result2.Value, result3.Value, result4.Value, result5.Value, result6.Value, result7.Value, result8.Value, result9.Value, result10.Value, result11.Value, result12.Value, result13.Value));
    }

    public static Result<(T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14)> Combine<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>(
        Result<T1> result1,
        Result<T2> result2,
        Result<T3> result3,
        Result<T4> result4,
        Result<T5> result5,
        Result<T6> result6,
        Result<T7> result7,
        Result<T8> result8,
        Result<T9> result9,
        Result<T10> result10,
        Result<T11> result11,
        Result<T12> result12,
        Result<T13> result13,
        Result<T14> result14)
    {
        var failures = CollectFailures(
            result1,
            result2,
            result3,
            result4,
            result5,
            result6,
            result7,
            result8,
            result9,
            result10,
            result11,
            result12,
            result13,
            result14);

        return failures.Length > 0
            ? Failure<(T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14)>(failures)
            : Success((result1.Value, result2.Value, result3.Value, result4.Value, result5.Value, result6.Value, result7.Value, result8.Value, result9.Value, result10.Value, result11.Value, result12.Value, result13.Value, result14.Value));
    }

    public static Result<(T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15)> Combine<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>(
        Result<T1> result1,
        Result<T2> result2,
        Result<T3> result3,
        Result<T4> result4,
        Result<T5> result5,
        Result<T6> result6,
        Result<T7> result7,
        Result<T8> result8,
        Result<T9> result9,
        Result<T10> result10,
        Result<T11> result11,
        Result<T12> result12,
        Result<T13> result13,
        Result<T14> result14,
        Result<T15> result15)
    {
        var failures = CollectFailures(
            result1,
            result2,
            result3,
            result4,
            result5,
            result6,
            result7,
            result8,
            result9,
            result10,
            result11,
            result12,
            result13,
            result14,
            result15);

        return failures.Length > 0
            ? Failure<(T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15)>(failures)
            : Success((result1.Value, result2.Value, result3.Value, result4.Value, result5.Value, result6.Value, result7.Value, result8.Value, result9.Value, result10.Value, result11.Value, result12.Value, result13.Value, result14.Value, result15.Value));
    }

    private static Error[] CollectFailures(params ReadOnlySpan<Result> results)
        => CollectFailures<Result>(results);

    private static Error[] CollectFailures<TResult>(ReadOnlySpan<TResult> results)
        where TResult : IResultState
    {
        if (results.Length == 0)
            return EmptyErrors;

        List<Error>? failures = null;
        HashSet<Error>? seen = null;

        foreach (var result in results)
        {
            if (!result.IsFailure)
                continue;

            foreach (var error in result.Errors)
                AddUniqueError(error, ref failures, ref seen);
        }

        return failures is null
            ? EmptyErrors
            : CreateErrorsArray(failures);
    }

    private static void AddUniqueError(
        Error error,
        ref List<Error>? failures,
        ref HashSet<Error>? seen)
    {
        if (error == Error.None)
            return;

        if (failures is null)
        {
            failures = [error];
            seen = [error];
            return;
        }

        if (seen!.Add(error))
            failures.Add(error);
    }

    private static Error[] CreateErrorsArray(List<Error> errors)
        => [.. errors];

    private static Result<TValue> CreateSuccessFromFactory<TValue>(Func<TValue>? successValueFactory)
        => successValueFactory is null
            ? Success(default(TValue)!)
            : Success(successValueFactory());
}
