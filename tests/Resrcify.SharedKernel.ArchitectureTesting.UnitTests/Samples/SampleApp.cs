using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Xunit;

namespace Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Samples;

/// <summary>
/// An app made for one test: assemblies of its projects and of their tests, with only the names the test layout rules
/// read. A type is written by its name below its project (<c>Features.Shards.Shard</c>); one ending with <c>Command</c>
/// or <c>Query</c> is a mediator request, and one starting with <c>I</c> and a capital an interface. A name after
/// <c>global::</c> is the type's full name, in a namespace that isn't its project's.
/// </summary>
internal sealed class SampleApp
{
    private const string Global = "global::";

    private static readonly ConstructorInfo Fact = typeof(FactAttribute).GetConstructors().Single();

    private readonly AssemblyLoadContext _context = new("sample app", isCollectible: true);

    private readonly List<Assembly> _assemblies = [];

    public IReadOnlyList<Assembly> Assemblies
        => _assemblies;

    public SampleApp WithProject(
        string project,
        params string[] types)
        => With(project, types, DefineType, uses: []);

    /// <summary>A test project whose every class has a test.</summary>
    public SampleApp WithTests(
        string project,
        params string[] testClasses)
        => With(project, testClasses, DefineTestClass, uses: []);

    /// <summary>A test project whose code uses a type of each of the app's projects named in <paramref name="uses"/>.</summary>
    public SampleApp WithTestsUsing(
        string[] uses,
        string project,
        params string[] testClasses)
        => With(project, testClasses, DefineTestClass, uses);

    /// <summary>A test project's types that aren't tests.</summary>
    public SampleApp WithTestCode(
        string project,
        params string[] types)
        => With(project, types, DefineType, uses: []);

    /// <summary>The type of the app named <paramref name="fullName"/>.</summary>
    public Type TypeOf(string fullName)
        => _assemblies
            .Select(assembly => assembly.GetType(fullName))
            .OfType<Type>()
            .Single();

    private SampleApp With(
        string project,
        string[] types,
        Func<ModuleBuilder, string, TypeBuilder> define,
        string[] uses)
    {
        var builder = new PersistedAssemblyBuilder(new AssemblyName(project), typeof(object).Assembly);
        var module = builder.DefineDynamicModule(project);
        foreach (var name in types)
        {
            var type = define(module, name.StartsWith(Global, StringComparison.Ordinal) ? name[Global.Length..] : $"{project}.{name}");
            foreach (var used in uses)
                type.DefineField(used, AnyTypeOf(used), FieldAttributes.Private);
            type.CreateType();
        }

        using var stream = new MemoryStream();
        builder.Save(stream);
        stream.Position = 0;
        _assemblies.Add(_context.LoadFromStream(stream));
        return this;
    }

    private Type AnyTypeOf(string project)
        => _assemblies
            .Single(assembly => assembly.GetName().Name == project)
            .GetTypes()[0];

    private static TypeBuilder DefineType(
        ModuleBuilder module,
        string fullName)
    {
        var name = fullName[(fullName.LastIndexOf('.', StringComparison.Ordinal) + 1)..];
        if (name.Length > 1 && name[0] == 'I' && char.IsUpper(name[1]))
            return module.DefineType(fullName, TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract);

        var type = module.DefineType(fullName, TypeAttributes.Public);
        if (name.EndsWith("Command", StringComparison.Ordinal) || name.EndsWith("Query", StringComparison.Ordinal))
            type.AddInterfaceImplementation(typeof(IRequest<int>));
        return type;
    }

    private static TypeBuilder DefineTestClass(
        ModuleBuilder module,
        string fullName)
    {
        var type = module.DefineType(fullName, TypeAttributes.Public);
        var test = type.DefineMethod("Passes", MethodAttributes.Public, typeof(void), Type.EmptyTypes);
        test.GetILGenerator().Emit(OpCodes.Ret);
        test.SetCustomAttribute(new CustomAttributeBuilder(
            Fact,
            [.. Fact.GetParameters().Select(parameter => parameter.DefaultValue)]));
        return type;
    }
}
