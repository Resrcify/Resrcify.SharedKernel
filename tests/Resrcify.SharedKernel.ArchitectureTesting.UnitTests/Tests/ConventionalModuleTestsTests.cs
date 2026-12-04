using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Abstractions.Modules;
using Resrcify.SharedKernel.ArchitectureTesting.Tests;
using Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Tests.SampleModules.Billing;
using Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Tests.SampleModules.Orders;
using Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Tests.SampleModules.Shipping;
using Resrcify.SharedKernel.Results.Primitives;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Tests;

/// <summary>
/// The module rules of <see cref="ConventionalModuleTests"/> on the sample modules (<c>SampleModules</c>): Billing uses
/// the Orders module's contract only, Shipping reaches past it and into its DbContext.
/// </summary>
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class ConventionalModuleTestsTests
{
    private const string Root = "Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Tests.SampleModules";

    [Fact]
    public void ThePublicSurfaceRule_Passes_WhenAModuleUsesAnothersContractOnly()
        => Should.NotThrow(new ModuleRules("Orders", "Billing").Modules_Should_ReachAnotherModuleOnlyThroughItsPublicSurface);

    [Fact]
    public void ThePublicSurfaceRule_NamesTheTypeThatReachesPastAnotherModulesContract()
    {
        var failure = Should.Throw<ShouldAssertException>(
            new ModuleRules("Orders", "Billing", "Shipping").Modules_Should_ReachAnotherModuleOnlyThroughItsPublicSurface);

        failure.Message.ShouldContain($"{typeof(ShipsOrderLines).FullName} → reaches module 'Orders' beyond its public surface");
        failure.Message.ShouldNotContain(typeof(BillsPlacedOrders).FullName!);
    }

    [Fact]
    public void TheDbContextRule_NamesTheTypeThatReferencesAnotherModulesDbContext()
    {
        var failure = Should.Throw<ShouldAssertException>(
            new ModuleRules("Orders", "Billing", "Shipping").Modules_Should_NotReferenceAnotherModulesDbContext);

        failure.Message.ShouldContain($"{typeof(ReadsOrdersDatabase).FullName} → references module 'Orders''s DbContext");
        failure.Message.ShouldNotContain(typeof(ShipsOrderLines).FullName!);
    }

    [Fact]
    public void TheDbContextRule_Passes_WhenNoModuleReadsAnothersDbContext()
        => Should.NotThrow(new ModuleRules("Orders", "Billing").Modules_Should_NotReferenceAnotherModulesDbContext);

    [Fact]
    public void TheContainerRule_NamesAHandlerNoListedModuleOwns()
    {
        var services = new ServiceCollection();
        services.AddTransient<IRequestHandler<PlaceSampleOrderCommand, Result>, PlaceSampleOrderCommandHandler>();
        services.AddTransient<IRequestHandler<ShipSampleOrderCommand, Result>, ShipSampleOrderCommandHandler>();

        var failure = Should.Throw<ShouldAssertException>(
            new ModuleRules(services, "Orders", "Billing").AppContainer_Should_HoldOnlyItsModulesHandlersAndConsumers);

        failure.Message.ShouldContain($"{typeof(ShipSampleOrderCommandHandler).FullName} → registered as IRequestHandler<ShipSampleOrderCommand, Result>");
        failure.Message.ShouldNotContain(typeof(PlaceSampleOrderCommandHandler).FullName!);
    }

    [Fact]
    public void TheContainerRule_Passes_WhenEveryHandlerIsAListedModules()
    {
        var services = new ServiceCollection();
        services.AddTransient<IRequestHandler<PlaceSampleOrderCommand, Result>, PlaceSampleOrderCommandHandler>();

        Should.NotThrow(new ModuleRules(services, "Orders").AppContainer_Should_HoldOnlyItsModulesHandlersAndConsumers);
    }

    private sealed class ModuleRules(
        IServiceCollection? services,
        params string[] modules)
        : ConventionalModuleTests
    {
        public ModuleRules(params string[] modules)
            : this(null, modules)
        {
        }

        protected override ModuleScope Modules { get; } = new(modules.Select(name => new SampleModule(name)));

        protected override IReadOnlyCollection<Assembly> Assemblies { get; } = [typeof(ShipsOrderLines).Assembly];

        protected override IServiceCollection? AppServices()
            => services;
    }

    private sealed class SampleModule(string name)
        : IAppModule
    {
        public string Name { get; } = name;

        public IReadOnlyList<string> Namespaces { get; } = [$"{Root}.{name}"];
    }
}
