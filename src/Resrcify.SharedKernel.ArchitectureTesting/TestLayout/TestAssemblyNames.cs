using System;

namespace Resrcify.SharedKernel.ArchitectureTesting.TestLayout;

/// <summary>What a test assembly's name says: that it holds tests, which kind, and which project it tests.</summary>
internal static class TestAssemblyNames
{
    /// <summary>Whether the last part of <paramref name="name"/> ends with <c>Tests</c> (<c>UnitTests</c>, <c>SystemTests</c>, <c>Tests</c>).</summary>
    public static bool IsTestAssembly(string name)
        => LastPartOf(name).EndsWith("Tests", StringComparison.Ordinal);

    /// <summary>Whether <paramref name="name"/> is a unit test assembly's: <c>&lt;Project&gt;.UnitTests</c> or <c>&lt;Project&gt;.Tests</c>.</summary>
    public static bool IsUnitTestAssembly(string name)
        => LastPartOf(name) is "UnitTests" or "Tests";

    /// <summary>
    /// The name without its last part: the project a unit test assembly tests, or the app a test assembly belongs to.
    /// </summary>
    public static string WithoutLastPart(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        var lastDot = name.LastIndexOf('.', StringComparison.Ordinal);
        return lastDot < 0 ? name : name[..lastDot];
    }

    private static string LastPartOf(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return name[(name.LastIndexOf('.', StringComparison.Ordinal) + 1)..];
    }
}
