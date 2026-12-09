using System;
using System.Collections.Generic;

namespace Resrcify.SharedKernel.DomainDrivenDesign.Primitives;

public abstract class Entity<TId>
    : IEquatable<Entity<TId>>
    where TId : notnull
{
    public TId Id { get; private init; }

    protected Entity(TId id)
    {
        Id = id;
    }

    public static bool operator ==(
        Entity<TId>? first,
        Entity<TId>? second)
    {
        if (ReferenceEquals(first, second))
            return true;
        if (first is null || second is null)
            return false;
        return first.Equals(second);
    }

    public static bool operator !=(
        Entity<TId>? first,
        Entity<TId>? second)
        => !(first == second);

    public override bool Equals(
        object? obj)
    {
        if (obj is null)
            return false;
        if (obj.GetType() != GetType())
            return false;
        if (obj is not Entity<TId> entity)
            return false;
        return EqualityComparer<TId>.Default.Equals(Id, entity.Id);
    }

    public bool Equals(
        Entity<TId>? other)
    {
        if (other is null)
            return false;
        if (other.GetType() != GetType())
            return false;
        return EqualityComparer<TId>.Default.Equals(Id, other.Id);
    }

    public override string ToString()
        => Id?.ToString() ?? string.Empty;

    public override int GetHashCode()
        => Id.GetHashCode() * 41;
}