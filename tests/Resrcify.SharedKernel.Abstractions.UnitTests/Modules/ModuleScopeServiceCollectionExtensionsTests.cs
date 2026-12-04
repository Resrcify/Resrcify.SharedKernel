using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Resrcify.SharedKernel.Abstractions.Modules;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Abstractions.UnitTests.Modules;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class ModuleScopeServiceCollectionExtensionsTests
{
    [Fact]
    public void FindModuleScope_IsNull_WithoutModules()
        => new ServiceCollection().FindModuleScope().ShouldBeNull();

    [Fact]
    public void AddModuleScope_KeepsTheScope_ForRegistrationAndRunTime()
    {
        var services = new ServiceCollection();
        var scope = new ModuleScope([new Module()]);

        services.AddModuleScope(scope);

        services.FindModuleScope().ShouldBeSameAs(scope);
        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<ModuleScope>().ShouldBeSameAs(scope);
    }

    [Fact]
    public void AddModuleScope_Twice_IsRefused()
    {
        var services = new ServiceCollection();
        services.AddModuleScope(new ModuleScope([new Module()]));

        Should.Throw<InvalidOperationException>(() => services.AddModuleScope(new ModuleScope([new Module()])));
    }

    private sealed class Module
        : IAppModule
    {
        public string Name => "Orders";

        public IReadOnlyList<string> Namespaces { get; } = ["Shop.Orders"];
    }
}
