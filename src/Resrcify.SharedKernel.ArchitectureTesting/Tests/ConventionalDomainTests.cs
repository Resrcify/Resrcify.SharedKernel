using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using NetArchTest.Rules;
using Resrcify.SharedKernel.Abstractions.DomainDrivenDesign;
using Resrcify.SharedKernel.ArchitectureTesting.Extensions;
using Resrcify.SharedKernel.ArchitectureTesting.Layering;
using Resrcify.SharedKernel.DomainDrivenDesign.Primitives;
using Resrcify.SharedKernel.Results.Primitives;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.ArchitectureTesting.Tests;

/// <summary>
/// Conventions for the Domain layer:
/// - All <see cref="IDomainEvent"/> implementations are sealed and end with "Event".
/// - All <see cref="Entity{TId}"/>-derived (entities + aggregate roots) types
///   have a private constructor.
/// - A value object written as a struct (one implementing <see cref="IValueObject"/>, as every
///   <see cref="ISingleValueObject{TSelf, TValue}"/> does) is a <c>readonly</c> struct implementing <see cref="IEquatable{T}"/>
///   of itself, as a <c>readonly record struct</c> is.
/// - Its layout, by the last part of a type's namespace (its folder), so it holds for a domain in feature folders
///   (<c>Domain/Features/&lt;Aggregate&gt;/…</c>) and for a flat one (<c>Domain/…</c>): a value object in
///   <c>ValueObjects</c>, an enum in <c>Enums</c>, a domain event in <c>Events</c>, an entity that isn't an aggregate root
///   in <c>Entities</c>, an aggregate root in none of those (nor <c>Services</c> or <c>Errors</c>), and the domain's
///   errors (a static <see cref="Error"/>, or a factory of one) in <c>Errors</c>. A nested type counts in its outermost
///   type's folder. Generated code is no part of it: a type marked <c>[GeneratedCode]</c>, and what
///   <see cref="IsLaidOut"/> leaves out (code a tool generates without that mark, e.g. contracts from a .proto).
/// </summary>
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit discovers tests on public abstract bases via inheritance.")]
public abstract class ConventionalDomainTests : BaseArchitectureTest
{
    private const string Layer = Layers.Domain;

    /// <summary>The folders that hold one kind of type each, where an aggregate root never is.</summary>
    private static readonly string[] RoleFolders = ["Entities", "ValueObjects", "Enums", "Events", "Services", "Errors"];

    protected ConventionalDomainTests()
    {
    }

    /// <summary>Checks the given layer assemblies (layer name → assembly) instead of the ones found by naming convention.</summary>
    protected ConventionalDomainTests(IReadOnlyDictionary<string, Assembly> layerAssemblies)
        : base(layerAssemblies)
    {
    }

    [SkippableFact]
    public virtual void ValueObjects_Should_BeInAValueObjectsFolder()
        => ShouldBeIn(IsValueObject, "ValueObjects", "a value object");

    /// <summary>A value object written as a struct is a <c>readonly</c> struct: its value never changes.</summary>
    [SkippableFact]
    public virtual void ValueObjectStructs_Should_BeReadOnly()
        => ValueObjectStructsShould(
            type => type.IsDefined(typeof(IsReadOnlyAttribute), inherit: false),
            "a value object struct that isn't readonly");

    /// <summary>
    /// A value object written as a struct implements <see cref="IEquatable{T}"/> of itself (a <c>record struct</c>
    /// does), so it is compared by its values without the boxing and reflection of <see cref="ValueType.Equals(object)"/>.
    /// </summary>
    [SkippableFact]
    public virtual void ValueObjectStructs_Should_BeEquatable()
        => ValueObjectStructsShould(
            type => typeof(IEquatable<>).MakeGenericType(type).IsAssignableFrom(type),
            "a value object struct that doesn't implement IEquatable of itself");

    [SkippableFact]
    public virtual void Enums_Should_BeInAnEnumsFolder()
        => ShouldBeIn(type => type.IsEnum, "Enums", "an enum");

    [SkippableFact]
    public virtual void DomainEvents_Should_BeInAnEventsFolder()
        => ShouldBeIn(type => type.IsClass && typeof(IDomainEvent).IsAssignableFrom(type), "Events", "a domain event");

    [SkippableFact]
    public virtual void ChildEntities_Should_BeInAnEntitiesFolder()
        => ShouldBeIn(type => Derives(type, typeof(Entity<>)) && !Derives(type, typeof(AggregateRoot<>)), "Entities", "an entity that isn't an aggregate root");

    [SkippableFact]
    public virtual void AggregateRoots_Should_NotBeInARoleFolder()
    {
        SkipIfNoAssembly(Layer);

        var failing = DomainTypes()
            .Where(type => !type.IsNested && Derives(type, typeof(AggregateRoot<>)))
            .Where(type => RoleFolders.Contains(FolderOf(type), StringComparer.Ordinal))
            .Select(type => $"{Layer}: {type.FullName} → an aggregate root in {FolderOf(type)} (an aggregate root is at its feature's root, or the domain's)")
            .ToList();

        failing.ShouldBeEmpty();
    }

    [SkippableFact]
    public virtual void Errors_Should_BeInAnErrorsFolder()
    {
        SkipIfNoAssembly(Layer);

        var failing = DomainTypes()
            .Where(DeclaresErrors)
            .Where(type => FolderOf(type) != "Errors")
            .Select(type => $"{Layer}: {type.FullName} → declares errors outside an Errors folder")
            .ToList();

        failing.ShouldBeEmpty();
    }

    [SkippableFact]
    public virtual void DomainEvents_Should_BeSealed()
    {
        SkipIfNoAssembly(Layer);

        Types
            .InAssembly(GetLayerAssembly(Layer)!)
            .That()
            .ImplementInterface(typeof(IDomainEvent))
            .And()
            .AreNotAbstract()
            .Should()
            .BeSealed()
            .Evaluate();
    }

    [SkippableFact]
    public virtual void DomainEvents_Should_HaveEventPostfix()
    {
        SkipIfNoAssembly(Layer);

        Types
            .InAssembly(GetLayerAssembly(Layer)!)
            .That()
            .ImplementInterface(typeof(IDomainEvent))
            .Should()
            .HaveNameEndingWith("Event", StringComparison.Ordinal)
            .Evaluate();
    }

    [SkippableFact]
    public virtual void Entities_Should_HavePrivateConstructor()
    {
        SkipIfNoAssembly(Layer);

        var entities = Types
            .InAssembly(GetLayerAssembly(Layer)!)
            .That()
            .Inherit(typeof(Entity<>))
            .And()
            .AreNotAbstract()
            .GetTypes();

        var failingTypes = new List<Type>();
        foreach (var type in entities)
        {
            var ctors = type.GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance);
            if (!ctors.Any(c => c.IsPrivate))
                failingTypes.Add(type);
        }

        failingTypes.ShouldBeEmpty();
    }

    // The domain's types of kind <paramref name="kind"/> (not nested: a nested type is its outer type's) each in a
    // folder named <paramref name="folder"/>.
    private void ShouldBeIn(Func<Type, bool> kind, string folder, string what)
    {
        SkipIfNoAssembly(Layer);

        var failing = DomainTypes()
            .Where(type => !type.IsNested && kind(type))
            .Where(type => FolderOf(type) != folder)
            .Select(type => $"{Layer}: {type.FullName} → {what} outside a {folder} folder")
            .ToList();

        failing.ShouldBeEmpty();
    }

    // Every value object of the domain written as a struct satisfies <paramref name="rule"/>.
    private void ValueObjectStructsShould(Func<Type, bool> rule, string what)
    {
        SkipIfNoAssembly(Layer);

        var failing = DomainTypes()
            .Where(type => type.IsValueType && IsValueObject(type))
            .Where(type => !rule(type))
            .Select(type => $"{Layer}: {type.FullName} → {what}")
            .ToList();

        failing.ShouldBeEmpty();
    }

    // A value object: a ValueObject class, or a class or struct implementing IValueObject (an ISingleValueObject does).
    private static bool IsValueObject(Type type)
        => type.IsSubclassOf(typeof(ValueObject)) ||
            !type.IsInterface && typeof(IValueObject).IsAssignableFrom(type);

    /// <summary>
    /// Whether the layout rules read <paramref name="type"/> (by default every type not marked <c>[GeneratedCode]</c>).
    /// Override it to leave out code a tool generates without that mark, by its namespace, e.g. the contracts a .proto
    /// generates; every other rule still holds for the rest of the domain.
    /// </summary>
    protected virtual bool IsLaidOut(Type type)
        => true;

    private IEnumerable<Type> DomainTypes()
        => GetLayerAssembly(Layer)!
            .GetTypes()
            .Where(type => !type.Name.Contains('<', StringComparison.Ordinal))
            .Where(type => !IsGenerated(type))
            .Where(IsLaidOut);

    // Marked [GeneratedCode], itself or its outermost type.
    private static bool IsGenerated(Type type)
    {
        var outer = type;
        while (outer.IsNested)
            outer = outer.DeclaringType!;
        return outer.IsDefined(typeof(GeneratedCodeAttribute), inherit: false);
    }

    // The last part of the namespace of the type, or of its outermost type when it's nested.
    private static string FolderOf(Type type)
    {
        var outer = type;
        while (outer.IsNested)
            outer = outer.DeclaringType!;
        return (outer.Namespace ?? string.Empty).Split('.')[^1];
    }

    private static bool Derives(Type type, Type generic)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (current.IsGenericType && current.GetGenericTypeDefinition() == generic)
                return true;
        }

        return false;
    }

    // A static Error of its own, or a static factory of one (a Func<..., Error>).
    private static bool DeclaresErrors(Type type)
        => type
            .GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Select(member => member switch
            {
                FieldInfo field => field.FieldType,
                PropertyInfo property => property.PropertyType,
                _ => null,
            })
            .Any(memberType => memberType == typeof(Error) ||
                memberType is { IsGenericType: true } && typeof(Delegate).IsAssignableFrom(memberType) &&
                memberType.GetGenericArguments()[^1] == typeof(Error));
}
