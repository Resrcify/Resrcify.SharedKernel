using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.ArchitectureTests.Tests;

/// <summary>
/// The packages are for any app, so nothing in them names one: not their code, comments, summaries and descriptions,
/// nor the READMEs published with them. Neither do the sample and the tests of the rules apps inherit. An
/// example speaks of an order service or a catalogue.
/// </summary>
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit requires public test classes for discovery.")]
public sealed class NeutralExamplesTests
{
    // Apps that use the packages, found in any longer name too.
    private static readonly string[] AppNames =
    [
        "Discord",
        "Oracle",
        "Sandbox",
        "Sentinel",
        "Shard",
        "Swgoh",
        "Titan",
        "Tournament",
    ];

    private static readonly string[] Folders =
    [
        "src",
        "samples",
        "tests/Resrcify.SharedKernel.ArchitectureTesting.UnitTests",
    ];

    private static readonly HashSet<string> TextFiles =
    [
        with(StringComparer.OrdinalIgnoreCase),
        ".cs",
        ".csproj",
        ".json",
        ".md",
        ".props",
        ".targets",
        ".xml",
    ];

    [Fact]
    public void ThePackages_ShouldNotNameAnApp()
    {
        var root = RepositoryRoot();

        Folders
            .SelectMany(folder => TextFilesIn(root, folder))
            .Append(Path.Combine(root, "README.md"))
            .SelectMany(file => LinesNamingAnApp(Path.GetRelativePath(root, file), File.ReadLines(file)))
            .ShouldBeEmpty("Name something neutral instead: an order service, a catalogue.");
    }

    [Theory]
    [InlineData("/// <c>OracleDbContext</c>")]
    [InlineData("queue: sandbox.requests")]
    public void AnAppName_ShouldBeFound_InALongerName(string line)
        => LinesNamingAnApp("Example.cs", ["namespace Shop.Orders;", line])
            .ShouldBe([$"Example.cs:2: {line}"]);

    private static IEnumerable<string> LinesNamingAnApp(
        string file,
        IEnumerable<string> lines)
        => lines
            .Select((line, index) => (Line: line.Trim(), Number: index + 1))
            .Where(line => AppNames.Any(name => line.Line.Contains(name, StringComparison.OrdinalIgnoreCase)))
            .Select(line => $"{file}:{line.Number}: {line.Line}");

    private static List<string> TextFilesIn(
        string root,
        string folder)
    {
        var files = Directory
            .EnumerateFiles(Path.Combine(root, folder), "*", SearchOption.AllDirectories)
            .Where(file => TextFiles.Contains(Path.GetExtension(file)) && !IsBuildOutput(Path.GetRelativePath(root, file)))
            .ToList();
        files.ShouldNotBeEmpty($"{folder} holds no text file");
        return files;
    }

    private static bool IsBuildOutput(string file)
        => file
            .Split(Path.DirectorySeparatorChar)
            .Any(folder => folder is "bin" or "obj");

    private static string RepositoryRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "Resrcify.SharedKernel.slnx")))
                return folder.FullName;
        }

        throw new DirectoryNotFoundException($"No folder above {AppContext.BaseDirectory} holds Resrcify.SharedKernel.slnx.");
    }
}
