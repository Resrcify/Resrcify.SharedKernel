using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Resrcify.SharedKernel.ArchitectureTesting.TestLayout;

/// <summary>
/// The types written in an assembly and the folder each lies in: its namespace below the assembly's name, with <c>/</c>
/// between its parts. Empty at the project's root (and for a type without a namespace, a top-level <c>Program</c>), the
/// whole namespace for a type outside the project's own.
/// </summary>
internal static class TypeFolders
{
    /// <summary>The top-level types of <paramref name="assembly"/>, without those the compiler makes. A nested type lies where its outer one does.</summary>
    public static IEnumerable<Type> TypesOf(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        return assembly
            .GetTypes()
            .Where(type => !type.IsNested && !type.Name.Contains('<', StringComparison.Ordinal));
    }

    public static string FolderOf(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);

        return FolderBelow(NameOf(type.Assembly), type);
    }

    /// <summary>
    /// Whether the type's namespace isn't its project's, so it doesn't tell its folder: a message contract named as its
    /// publisher's, the public client of a package.
    /// </summary>
    public static bool HasANamespaceOfItsOwn(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);

        var project = NameOf(type.Assembly);
        return type.Namespace is { } inside
            && inside != project
            && !inside.StartsWith(project + ".", StringComparison.Ordinal);
    }

    /// <summary>
    /// The folder a test of <paramref name="type"/> lies in: the type's own, and for a type of a project below
    /// <paramref name="testedProject"/> that project's part of the name first (<c>Testing/Hosts</c> for a type in
    /// <c>Hosts</c> of <c>Titan.Bus.Testing</c>, tested with <c>Titan.Bus</c>).
    /// </summary>
    public static string FolderForATestOf(
        Type type,
        string testedProject)
    {
        ArgumentNullException.ThrowIfNull(type);

        return NameOf(type.Assembly).StartsWith(testedProject + ".", StringComparison.Ordinal)
            ? FolderBelow(testedProject, type)
            : FolderOf(type);
    }

    public static string NameOf(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        return assembly.GetName().Name!;
    }

    private static string FolderBelow(
        string root,
        Type type)
    {
        var inside = type.Namespace ?? NameOf(type.Assembly);
        if (inside == root)
            return string.Empty;

        return inside.StartsWith(root + ".", StringComparison.Ordinal)
            ? AsFolder(inside[(root.Length + 1)..])
            : AsFolder(inside);
    }

    private static string AsFolder(string namespaceParts)
        => namespaceParts.Replace('.', '/');
}
