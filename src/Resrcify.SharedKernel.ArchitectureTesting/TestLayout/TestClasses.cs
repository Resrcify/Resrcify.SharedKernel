using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit.v3;

namespace Resrcify.SharedKernel.ArchitectureTesting.TestLayout;

/// <summary>Finds the test classes of an assembly and what each says it tests: its name without <c>Tests</c>.</summary>
internal static class TestClasses
{
    private const string Suffix = "Tests";

    public static IEnumerable<Type> Of(Assembly assembly)
        => TypeFolders
            .TypesOf(assembly)
            .Where(IsTestClass);

    /// <summary>Whether <paramref name="type"/> is a concrete class with a test: its own, an inherited one or a nested class's.</summary>
    public static bool IsTestClass(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);

        return type is { IsClass: true, IsAbstract: false }
            && (HasATest(type) || type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).Any(IsTestClass));
    }

    public static bool IsNamedAsATest(Type testClass)
    {
        ArgumentNullException.ThrowIfNull(testClass);

        return testClass.Name.Length > Suffix.Length
            && testClass.Name.EndsWith(Suffix, StringComparison.Ordinal);
    }

    public static string SubjectOf(Type testClass)
    {
        ArgumentNullException.ThrowIfNull(testClass);

        return testClass.Name[..^Suffix.Length];
    }

    private static bool HasATest(Type type)
        => type
            .GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public)
            .Any(method => method
                .GetCustomAttributesData()
                .Any(attribute => typeof(IFactAttribute).IsAssignableFrom(attribute.AttributeType)));
}
