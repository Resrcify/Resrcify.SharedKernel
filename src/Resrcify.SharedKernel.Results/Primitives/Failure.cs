using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Runtime.InteropServices;

namespace Resrcify.SharedKernel.Results.Primitives;

/// <summary>
/// The failure case of a <see cref="Result"/>, a <see cref="Result{TValue}"/> or an <see cref="Outcome{TValue, TError}"/>:
/// why it failed, at least one error, in the order they were found.
/// </summary>
/// <remarks>
/// A struct over the error array, so a failure costs the array and nothing more, and a result holds it without boxing.
/// Two failures are equal when they hold the same errors in the same order. Its <see langword="default"/> (a result
/// nobody made) holds <see cref="Error.Uninitialized"/>, so it is never a failure without an error.
/// <para>
/// Matched as a case of the result: <c>result switch { var value =&gt; ..., Failure { Errors: [var first, ..] } =&gt; ... }</c>.
/// </para>
/// </remarks>
public readonly struct Failure
    : IEquatable<Failure>
{
    private static readonly ImmutableArray<Error> UninitializedErrors = [Error.Uninitialized];

    /// <summary>A failure with one error.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="error"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="error"/> is <see cref="Error.None"/>.</exception>
    public Failure(Error error)
    {
        // A null error isn't "no error" (that is Error.None): every reader of a failure's errors dereferences them.
        ArgumentNullException.ThrowIfNull(error);

        if (error == Error.None)
            throw new InvalidOperationException("A failure's error can't be Error.None.");

        Errors = [error];
    }

    /// <summary>A failure with <paramref name="errors"/>, copied: the failure can't change, whatever the caller does with its list.</summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="errors"/> is null or empty, or contains <see langword="null"/> or <see cref="Error.None"/>.
    /// </exception>
    public Failure(IReadOnlyList<Error> errors)
        : this(Copy(errors), trusted: true)
    {
    }

    /// <summary>A failure with <paramref name="errors"/>, checked but not copied: an immutable array can't change.</summary>
    /// <inheritdoc cref="Failure(IReadOnlyList{Error})"/>
    public Failure(ImmutableArray<Error> errors)
        : this(Check(errors), trusted: true)
    {
    }

    // Errors already checked (and owned by this failure, or immutable).
    private Failure(ImmutableArray<Error> errors, bool trusted)
    {
        _ = trusted;
        Errors = errors;
    }

    /// <summary>Why the result failed: at least one error.</summary>
    public ImmutableArray<Error> Errors => field.IsDefault ? UninitializedErrors : field;

    public static implicit operator Failure(Error error) => new(error);

    public static bool operator ==(Failure left, Failure right) => left.Equals(right);

    public static bool operator !=(Failure left, Failure right) => !left.Equals(right);

    public bool Equals(Failure other)
        => Errors.AsSpan().SequenceEqual(other.Errors.AsSpan());

    public override bool Equals(object? obj)
        => obj is Failure other && Equals(other);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var error in Errors)
            hash.Add(error);

        return hash.ToHashCode();
    }

    /// <summary>The errors, one <c>"Code: Message"</c> per error, separated by <c>"; "</c>.</summary>
    public override string ToString()
        => string.Join("; ", Errors);

    private static ImmutableArray<Error> Copy(IReadOnlyList<Error> errors)
    {
        if (errors is null || errors.Count == 0)
            throw new ArgumentException("A failure needs at least one error.", nameof(errors));

        Error[] copy = [.. errors];
        return Check(ImmutableCollectionsMarshal.AsImmutableArray(copy));
    }

    private static ImmutableArray<Error> Check(ImmutableArray<Error> errors)
    {
        if (errors.IsDefaultOrEmpty)
            throw new ArgumentException("A failure needs at least one error.", nameof(errors));

        foreach (var error in errors)
        {
            if (error is null)
                throw new ArgumentException("A failure's errors can't include null.", nameof(errors));

            if (error == Error.None)
                throw new ArgumentException("A failure's errors can't include Error.None.", nameof(errors));
        }

        return errors;
    }
}
