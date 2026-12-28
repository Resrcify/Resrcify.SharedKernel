using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Resrcify.SharedKernel.Abstractions.DomainDrivenDesign;

namespace Resrcify.SharedKernel.DomainDrivenDesign.Primitives;

/// <summary>
/// A <see cref="ValueObject"/> that wraps one value (an id, a name, a code) and compares it without allocating.
/// <para>
/// Two are equal when they are the same type and their <see cref="ISingleValueObject{TSelf, TValue}.Value"/>s are equal
/// by <see cref="EqualityComparer{T}.Default"/>: what <see cref="ValueObject"/> answers for a value object whose one
/// atomic value is its <c>Value</c>. <c>==</c>, <c>!=</c>, <see cref="Equals(object)"/>, <see cref="GetHashCode"/> and a
/// dictionary lookup box nothing and build no iterator.
/// </para>
/// <para>
/// A single-value class switches to it by its base class alone:
/// <c>: ValueObject, ISingleValueObject&lt;CustomerId, string&gt;</c> becomes
/// <c>: SingleValueObject&lt;CustomerId, string&gt;, ISingleValueObject&lt;CustomerId, string&gt;</c>. Its own
/// <see cref="ValueObject.GetAtomicValues"/> may stay (it still makes <see cref="ValueObject.ToString"/>) or go (this
/// one yields <c>Value</c>). A value object whose atomic values are anything other than its <c>Value</c> alone stays on
/// <see cref="ValueObject"/>.
/// </para>
/// </summary>
/// <typeparam name="TSelf">The value object itself: the class deriving from this one.</typeparam>
/// <typeparam name="TValue">The type of the wrapped value.</typeparam>
public abstract class SingleValueObject<TSelf, TValue>
    : ValueObject,
    IEquatable<TSelf>
    where TSelf : SingleValueObject<TSelf, TValue>, ISingleValueObject<TSelf, TValue>
{
    /// <summary>Checks that the value object is its <typeparamref name="TSelf"/>, which every comparison then reads it as.</summary>
    /// <exception cref="InvalidOperationException">The class deriving from this one is not <typeparamref name="TSelf"/>.</exception>
    protected SingleValueObject()
    {
        if (!IsSelf(this))
            throw new InvalidOperationException(
                $"{GetType().Name} derives SingleValueObject<{typeof(TSelf).Name}, {typeof(TValue).Name}>: its first type argument must be itself.");
    }

    private static bool IsSelf(
        SingleValueObject<TSelf, TValue> valueObject)
        => valueObject is TSelf;

    private TValue OwnValue
        => Unsafe.As<TSelf>(this).Value;

    public override IEnumerable<object> GetAtomicValues()
    {
        yield return OwnValue!;
    }

    /// <summary>Equal when both are the same type of value object with equal values.</summary>
    public bool Equals(
        TSelf? other)
    {
        if (other is null)
            return false;
        if (ReferenceEquals(this, other))
            return true;
        return other.GetType() == GetType() &&
            EqualityComparer<TValue>.Default.Equals(
                OwnValue,
                other.Value);
    }

    public override bool Equals(
        object? obj)
        => obj is TSelf other &&
            Equals(other);

    public override int GetHashCode()
        => OwnValue is { } value
            ? EqualityComparer<TValue>.Default.GetHashCode(value)
            : 0;

    private protected override bool ValuesAreEqual(
        ValueObject other)
        => EqualityComparer<TValue>.Default.Equals(
            OwnValue,
            Unsafe.As<TSelf>(other).Value);
}
