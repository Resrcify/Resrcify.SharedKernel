namespace Resrcify.SharedKernel.Abstractions.DomainDrivenDesign;

/// <summary>
/// Marks a value object: a value defined by what it holds, with no identity of its own.
/// <para>
/// The class <c>ValueObject</c> implements it, and so does every <see cref="ISingleValueObject{TSelf, TValue}"/>. A value
/// object written as a <c>readonly record struct</c> (it cannot derive from the class) implements it, or
/// <see cref="ISingleValueObject{TSelf, TValue}"/>, so the domain conventions (<c>Resrcify.SharedKernel.ArchitectureTesting</c>)
/// find it: in a <c>ValueObjects</c> folder, and <c>readonly</c> when it is a struct.
/// </para>
/// </summary>
public interface IValueObject;
