using System;
using System.Reflection;

namespace Resrcify.SharedKernel.Abstractions.UnitTests.Modules;

/// <summary>
/// A type that reports the namespace it is given: the scope reads only a type's namespace. Each is its own type (a
/// delegator otherwise equals the type it delegates to, and the scope remembers each type's owner).
/// </summary>
internal sealed class NamespacedType(string? typeNamespace)
    : TypeDelegator(typeof(object))
{
    public override string? Namespace { get; } = typeNamespace;

    public override bool Equals(object? o)
        => ReferenceEquals(this, o);

    public override bool Equals(Type? o)
        => ReferenceEquals(this, o);

    public override int GetHashCode()
        => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
}
