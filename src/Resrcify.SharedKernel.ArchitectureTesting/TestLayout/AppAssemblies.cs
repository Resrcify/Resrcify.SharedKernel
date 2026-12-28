using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Resrcify.SharedKernel.ArchitectureTesting.Layering;

namespace Resrcify.SharedKernel.ArchitectureTesting.TestLayout;

/// <summary>An app's assemblies as the test layout rules read them: those with tests, and those they test.</summary>
internal sealed class AppAssemblies
{
    public IReadOnlyList<Assembly> Tests { get; }

    public IReadOnlyList<Assembly> Tested { get; }

    public AppAssemblies(IEnumerable<Assembly> assemblies)
    {
        var byKind = assemblies
            .OrderBy(TypeFolders.NameOf, StringComparer.Ordinal)
            .ToLookup(assembly => TestAssemblyNames.IsTestAssembly(TypeFolders.NameOf(assembly)));
        Tests = byKind[true].ToArray();
        Tested = byKind[false].ToArray();
    }

    /// <summary>
    /// The projects a unit test assembly can test: the one it is named after, and the app's others its code uses.
    /// </summary>
    public IEnumerable<Assembly> UsedBy(Assembly testAssembly)
    {
        ArgumentNullException.ThrowIfNull(testAssembly);

        var used = testAssembly
            .GetReferencedAssemblies()
            .Select(reference => reference.Name!)
            .Append(TestAssemblyNames.WithoutLastPart(TypeFolders.NameOf(testAssembly)))
            .ToHashSet(StringComparer.Ordinal);

        return Tested.Where(assembly => used.Contains(TypeFolders.NameOf(assembly)));
    }

    /// <summary>
    /// The assemblies of the app <paramref name="testAssembly"/> belongs to that lie beside it in its output folder:
    /// for <c>Shop.Orders.ArchitectureTests</c>, <c>Shop.Orders</c> and every <c>Shop.Orders.*</c>.
    /// </summary>
    public static AppAssemblies Of(Assembly testAssembly)
        => new(LayerAssemblyResolver.ResolveApp(testAssembly));
}
