using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Resrcify.SharedKernel.Abstractions.Modules;
using Resrcify.SharedKernel.Abstractions.UnitTests.Samples;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Abstractions.UnitTests.Modules;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class ModuleScopeTests
{
    private static readonly TestModule Orders = new("Orders", "Shop.Orders");
    private static readonly TestModule Billing = new("Billing", "Shop.Billing", "Shop.Payments");

    [Fact]
    public void Modules_KeepTheAppsOrder()
    {
        var scope = new ModuleScope([Billing, Orders]);

        scope.Modules.ShouldBe([Billing, Orders]);
    }

    [Theory]
    [InlineData("Shop.Orders", "Orders")]
    [InlineData("Shop.Orders.Features.Place", "Orders")]
    [InlineData("Shop.Payments.Cards", "Billing")]
    public void ModuleOf_IsTheModuleWhosePrefixIsTheNamespaceOrStartsItUpToADot(
        string typeNamespace,
        string expected)
    {
        var scope = new ModuleScope([Orders, Billing]);

        scope.ModuleOf(TypeIn(typeNamespace))!.Name.ShouldBe(expected);
        scope.Owns(TypeIn(typeNamespace)).ShouldBeTrue();
    }

    [Theory]
    [InlineData("Shop.OrdersArchive")]
    [InlineData("Shop")]
    [InlineData("Other.Shop.Orders")]
    public void ModuleOf_IsNull_ForANamespaceNoPrefixCovers(string typeNamespace)
    {
        var scope = new ModuleScope([Orders, Billing]);

        scope.ModuleOf(TypeIn(typeNamespace)).ShouldBeNull();
        scope.Owns(TypeIn(typeNamespace)).ShouldBeFalse();
    }

    [Fact]
    public void ModuleOf_IsNull_ForATypeWithoutANamespace()
        => new ModuleScope([Orders]).Owns(new NamespacedType(null)).ShouldBeFalse();

    [Fact]
    public void ModuleOf_IsTheLongestPrefix_WhenPrefixesNest()
    {
        var reporting = new TestModule("Reporting", "Shop.Orders.Reports");
        var scope = new ModuleScope([Orders, reporting]);

        scope.ModuleOf(TypeIn("Shop.Orders.Reports.Daily")).ShouldBeSameAs(reporting);
        scope.ModuleOf(TypeIn("Shop.Orders.Place")).ShouldBeSameAs(Orders);
    }

    [Fact]
    public void Find_IsTheModuleOfThatName()
    {
        var scope = new ModuleScope([Orders, Billing]);

        scope.Find("Billing").ShouldBeSameAs(Billing);
        scope.Find("Shipping").ShouldBeNull();
    }

    [Fact]
    public void AModuleWithoutNamespaces_OwnsNothing()
    {
        var infrastructure = new TestModule("Cache");
        var scope = new ModuleScope([infrastructure]);

        scope.Modules.ShouldHaveSingleItem();
        scope.Owns(typeof(ModuleScopeTests)).ShouldBeFalse();
    }

    [Fact]
    public void TwoModulesWithOneName_AreRefused()
        => Should.Throw<ArgumentException>(() => new ModuleScope([Orders, new TestModule("Orders", "Shop.Other")]))
            .Message.ShouldContain("Two modules are named 'Orders'");

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void AModuleWithoutAName_IsRefused(string name)
        => Should.Throw<ArgumentException>(() => new ModuleScope([new TestModule(name, "Shop.Orders")]));

    [Fact]
    public void ANamespaceTwoModulesList_IsRefused()
        => Should.Throw<ArgumentException>(() => new ModuleScope([Orders, new TestModule("Archive", "Shop.Orders")]))
            .Message.ShouldContain("listed by 'Orders' and 'Archive'");

    [Theory]
    [InlineData("")]
    [InlineData("Shop.Orders.")]
    public void AnEmptyPrefixOrOneEndingInADot_IsRefused(string prefix)
        => Should.Throw<ArgumentException>(() => new ModuleScope([new TestModule("Orders", prefix)]));

    [Fact]
    public void ANullModule_IsRefused()
        => Should.Throw<ArgumentException>(() => new ModuleScope([Orders, null!]));

    [Theory]
    [InlineData("Shop.Orders", true)]
    [InlineData("Shop.Orders.Features.Place", true)]
    [InlineData("Shop.Payments.Cards", true)]
    [InlineData("Shop.OrdersArchive", false)]
    [InlineData("Shop", false)]
    [InlineData("Other.Shop.Orders", false)]
    public void IsWithin_IsTheScopesRule_WithoutAScope(
        string typeNamespace,
        bool expected)
    {
        string[] namespaces = ["Shop.Orders", "Shop.Payments"];

        ModuleScope.IsWithin(TypeIn(typeNamespace), namespaces).ShouldBe(expected);
        new ModuleScope([new TestModule("Shop", namespaces)]).Owns(TypeIn(typeNamespace)).ShouldBe(expected);
    }

    [Fact]
    public void IsWithin_IsFalse_ForATypeWithoutANamespace_OrNoPrefixes_OrAnEmptyOne()
    {
        ModuleScope.IsWithin(new NamespacedType(null), ["Shop.Orders"]).ShouldBeFalse();
        ModuleScope.IsWithin(TypeIn("Shop.Orders"), []).ShouldBeFalse();
        ModuleScope.IsWithin(TypeIn("Shop.Orders"), [""]).ShouldBeFalse();
    }

    [Fact]
    public void IsWithin_RefusesNulls()
    {
        Should.Throw<ArgumentNullException>(() => ModuleScope.IsWithin(null!, ["Shop.Orders"]));
        Should.Throw<ArgumentNullException>(() => ModuleScope.IsWithin(typeof(ModuleScopeTests), null!));
    }

    private static NamespacedType TypeIn(string typeNamespace)
        => new NamespacedType(typeNamespace);

    private sealed class TestModule(
        string name,
        params string[] namespaces)
        : IAppModule
    {
        public string Name { get; } = name;

        public IReadOnlyList<string> Namespaces { get; } = namespaces;
    }
}
