using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using Resrcify.SharedKernel.ArchitectureTesting.TestLayout;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.ArchitectureTesting.Tests;

/// <summary>
/// The test projects follow the structure of the projects they test, read from the types' namespaces (their folders):
/// <list type="bullet">
///   <item>a unit test class (<c>*.UnitTests</c>, <c>*.Tests</c>) lies in the same folder below its test project as the
///   class it tests below its own, and is named <c>&lt;Class&gt;Tests</c> or <c>&lt;Class&gt;&lt;Aspect&gt;Tests</c>
///   (<see cref="UnitTests_Should_LieInTheFolderOfTheClassTheyTest"/>); a test of several classes together carries the
///   name of the one it starts from;</item>
///   <item>every other test class (<c>*.IntegrationTests</c>, <c>*.ComponentTests</c>, <c>*.SystemTests</c>, ...) that
///   carries a request's or its use case's name lies in the request's folder (<c>Features/&lt;Aggregate&gt;/&lt;UseCase&gt;</c>),
///   and none lies in its project's root unless the class it tests does
///   (<see cref="OtherTests_Should_LieInTheFolderOfWhatTheyTest"/>);</item>
///   <item>what isn't a test lies in a folder named by its purpose (<c>Fixtures</c>, <c>Builders</c>), never in the
///   project's root or in one of <see cref="CatchAllFolders"/>
///   (<see cref="TestCode_Should_LieInAFolderNamedByItsPurpose"/>).</item>
/// </list>
/// The app's test assemblies are found beside this test class' own, named <c>&lt;App&gt;.*</c>: reference each test
/// project from the project this class is in. One that isn't referenced isn't checked.
/// </summary>
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit discovers tests on public abstract bases via inheritance.")]
public abstract class ConventionalTestLayoutTests
{
    private readonly AppAssemblies _app;

    protected ConventionalTestLayoutTests()
        => _app = AppAssemblies.Of(GetType().Assembly);

    /// <summary>Checks the given assemblies, the test assemblies and those they test, instead of the ones found by naming convention.</summary>
    protected ConventionalTestLayoutTests(IEnumerable<Assembly> assemblies)
        => _app = new(assemblies);

    /// <summary>The test classes that keep a place or a name of their own, each with the reason.</summary>
    protected virtual IReadOnlyDictionary<Type, string> LeftOut { get; } = new Dictionary<Type, string>();

    /// <summary>
    /// The folder names that say nothing about what is in them. A test project may still have one where the project it
    /// tests has the same folder.
    /// </summary>
    protected virtual IReadOnlyCollection<string> CatchAllFolders { get; } =
        ["Shared", "Common", "Helpers", "Utils", "Utilities", "TestUtils", "Support", "Misc", "Data", "TestData"];

    [Fact]
    public virtual void UnitTests_Should_LieInTheFolderOfTheClassTheyTest()
    {
        var assemblies = _app.Tests.Where(HoldsUnitTests).ToArray();
        Assert.SkipWhen(assemblies.Length == 0, "No unit test assembly was found: reference the unit test projects.");

        Misplaced(assemblies)
            .ShouldBeEmpty();
    }

    [Fact]
    public virtual void OtherTests_Should_LieInTheFolderOfWhatTheyTest()
        => Misplaced(_app.Tests.Where(assembly => !HoldsUnitTests(assembly)))
            .ShouldBeEmpty();

    [Fact]
    public virtual void TestCode_Should_LieInAFolderNamedByItsPurpose()
        => _app.Tests
            .SelectMany(TypeFolders.TypesOf)
            .Select(CodeViolationOf)
            .OfType<string>()
            .ShouldBeEmpty();

    /// <summary>A class listed in <see cref="LeftOut"/> that keeps the rule by now is taken off the list.</summary>
    [Fact]
    public virtual void LeftOut_Should_NameOnlyClassesThatBreakTheRule()
        => LeftOut.Keys
            .Where(testClass => ViolationOf(testClass, SubjectsFor(testClass.Assembly)) is null)
            .Select(testClass => $"{testClass.FullName} → keeps the rule: take it off the list")
            .ShouldBeEmpty();

    private string[] Misplaced(IEnumerable<Assembly> testAssemblies)
        => testAssemblies
            .SelectMany(assembly =>
            {
                var subjects = SubjectsFor(assembly);
                return TestClasses
                    .Of(assembly)
                    .Where(testClass => !LeftOut.ContainsKey(testClass))
                    .Select(testClass => ViolationOf(testClass, subjects));
            })
            .OfType<string>()
            .ToArray();

    private TestSubjects SubjectsFor(Assembly testAssembly)
        => new(HoldsUnitTests(testAssembly)
            ? _app.UsedBy(testAssembly)
            : _app.Tested);

    /// <summary>What about <paramref name="testClass"/> breaks the rule, <see langword="null"/> when nothing does.</summary>
    private static string? ViolationOf(
        Type testClass,
        TestSubjects subjects)
    {
        if (!TestClasses.IsNamedAsATest(testClass))
            return $"{testClass.FullName} → isn't named <Class>Tests or <Class><Aspect>Tests, after the class it tests";

        return HoldsUnitTests(testClass.Assembly)
            ? UnitTestViolationOf(testClass, subjects)
            : OtherTestViolationOf(testClass, subjects);
    }

    private static string? UnitTestViolationOf(
        Type testClass,
        TestSubjects subjects)
    {
        var tested = subjects.TypesOf(TestClasses.SubjectOf(testClass));
        if (tested.Count == 0)
            return $"{testClass.FullName} → starts with the name of no class it can test: name it <Class>Tests or <Class><Aspect>Tests";

        return LiesWithOneOf(testClass, tested)
            ? null
            : BelongsWith(testClass, tested, "tests");
    }

    private static string? OtherTestViolationOf(
        Type testClass,
        TestSubjects subjects)
    {
        var subject = TestClasses.SubjectOf(testClass);
        var requests = subjects.RequestsOf(subject);
        if (requests.Count > 0)
        {
            return LiesWithOneOf(testClass, requests)
                ? null
                : BelongsWith(testClass, requests, "sends");
        }

        if (TypeFolders.FolderOf(testClass).Length > 0 || LiesWithOneOf(testClass, subjects.TypesOf(subject)))
            return null;

        return $"{testClass.FullName} → lies in its project's root: it belongs in a folder named after what it tests";
    }

    private static bool LiesWithOneOf(
        Type testClass,
        IReadOnlyList<Type> tested)
        => tested.Any(type => TypeFolders.HasANamespaceOfItsOwn(type)
            ? TypeFolders.FolderOf(testClass).Length > 0
            : FolderFor(testClass, type) == TypeFolders.FolderOf(testClass));

    private static string BelongsWith(
        Type testClass,
        IReadOnlyList<Type> tested,
        string relation)
    {
        var places = tested
            .Select(type => $"{relation} {type.FullName}, so it belongs in {PlaceFor(testClass, type)}")
            .Distinct(StringComparer.Ordinal);

        return $"{testClass.FullName} → {string.Join(", or ", places)}";
    }

    private static string FolderFor(
        Type testClass,
        Type tested)
        => HoldsUnitTests(testClass.Assembly)
            ? TypeFolders.FolderForATestOf(tested, TestAssemblyNames.WithoutLastPart(TypeFolders.NameOf(testClass.Assembly)))
            : TypeFolders.FolderOf(tested);

    private static string PlaceFor(
        Type testClass,
        Type tested)
    {
        if (TypeFolders.HasANamespaceOfItsOwn(tested))
            return "that class' folder (its namespace doesn't tell which)";

        var folder = FolderFor(testClass, tested);
        return folder.Length == 0
            ? "its project's root"
            : folder;
    }

    private string? CodeViolationOf(Type type)
    {
        if (LiesInItsProjectsRoot(type) && !TestClasses.IsTestClass(type))
            return $"{type.FullName} → isn't a test and lies in its project's root: it belongs in a folder named by its purpose";

        return CatchAllFolderOf(type) is { } folder
            ? $"{type.FullName} → lies in {folder}: name the folder after what is in it"
            : null;
    }

    /// <summary>A type without a namespace is made by a tool or a top-level program: nobody chose its folder.</summary>
    private static bool LiesInItsProjectsRoot(Type type)
        => type.Namespace is not null
            && TypeFolders.FolderOf(type).Length == 0;

    private string? CatchAllFolderOf(Type type)
    {
        var parts = TypeFolders.FolderOf(type).Split('/');
        var catchAll = Array.FindIndex(parts, part => CatchAllFolders.Contains(part, StringComparer.Ordinal));
        if (catchAll < 0)
            return null;

        var folder = string.Join('/', parts.Take(catchAll + 1));
        return IsFolderOfATestedProject(folder)
            ? null
            : folder;
    }

    private bool IsFolderOfATestedProject(string folder)
        => _app.Tested
            .SelectMany(TypeFolders.TypesOf)
            .Select(TypeFolders.FolderOf)
            .Any(tested => tested == folder || tested.StartsWith(folder + "/", StringComparison.Ordinal));

    private static bool HoldsUnitTests(Assembly assembly)
        => TestAssemblyNames.IsUnitTestAssembly(TypeFolders.NameOf(assembly));
}
