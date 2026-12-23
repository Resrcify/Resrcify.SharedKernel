using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Resrcify.SharedKernel.ArchitectureTesting.Tests;
using Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Samples;
using Shouldly;
using Xunit;
using Xunit.Sdk;

namespace Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Tests;

/// <summary>The test layout rules of <see cref="ConventionalTestLayoutTests"/>, each on a small app (<see cref="SampleApp"/>).</summary>
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class ConventionalTestLayoutTestsTests
{
    private const string Domain = "Shop.Orders.Domain";
    private const string Application = "Shop.Orders.Application";
    private const string Persistence = "Shop.Orders.Persistence";
    private const string Presentation = "Shop.Orders.Presentation";
    private const string DomainTests = "Shop.Orders.Domain.UnitTests";
    private const string ApplicationTests = "Shop.Orders.Application.UnitTests";
    private const string IntegrationTests = "Shop.Orders.IntegrationTests";

    [Theory]
    [InlineData("Features.Orders.Entities.OrderLineTests", "a class")]
    [InlineData("Features.Orders.Entities.OrderLinePriceTests", "a class and an aspect")]
    [InlineData("Features.Orders.OrderTests", "a class whose name another one starts with")]
    [InlineData("Features.Orders.Services.PriceRulesTests", "an interface without its I")]
    [InlineData("PriceClockTests", "a class in its project's root")]
    public void UnitTestRule_ShouldPass_WhenTheTestLiesWhereItsClassDoes(
        string testClass,
        string what)
    {
        var app = Orders().WithTests(DomainTests, testClass);

        Should.NotThrow(new Rules(app).UnitTests_Should_LieInTheFolderOfTheClassTheyTest, what);
    }

    [Fact]
    public void UnitTestRule_ShouldNameTheTestItsClassAndTheFolder_WhenItLiesElsewhere()
    {
        var app = Orders().WithTests(DomainTests, "Features.Orders.OrderLinePriceTests");

        FailureOf(new Rules(app).UnitTests_Should_LieInTheFolderOfTheClassTheyTest).ShouldContain(
            $"{DomainTests}.Features.Orders.OrderLinePriceTests → tests {Domain}.Features.Orders.Entities.OrderLine, so it belongs in Features/Orders/Entities");
    }

    [Fact]
    public void UnitTestRule_ShouldNameTheProjectsRoot_WhenTheClassLiesThere()
    {
        var app = Orders().WithTests(DomainTests, "Features.Orders.PriceClockTests");

        FailureOf(new Rules(app).UnitTests_Should_LieInTheFolderOfTheClassTheyTest)
            .ShouldContain($"tests {Domain}.PriceClock, so it belongs in its project's root");
    }

    [Fact]
    public void UnitTestRule_ShouldPassInEitherFolder_WhenTwoFeaturesShareTheClassName()
    {
        var app = new SampleApp()
            .WithProject(Domain, "Features.Guilds.Tracking", "Features.Players.Tracking")
            .WithTests(DomainTests, "Features.Guilds.TrackingTests", "Features.Players.TrackingTests");

        Should.NotThrow(new Rules(app).UnitTests_Should_LieInTheFolderOfTheClassTheyTest);
    }

    [Fact]
    public void UnitTestRule_ShouldTakeAClassOfAnotherProject_WhenTheTestsUseThatProject()
    {
        var app = Orders()
            .WithProject(Application, "ApplicationServiceRegistration")
            .WithTestsUsing([Domain], ApplicationTests, "Features.Orders.Entities.OrderLineTests");

        Should.NotThrow(new Rules(app).UnitTests_Should_LieInTheFolderOfTheClassTheyTest);
    }

    [Fact]
    public void UnitTestRule_ShouldNotTakeAClassOfAnotherProject_WhenTheTestsDontUseIt()
    {
        var app = Orders()
            .WithProject(Application, "ApplicationServiceRegistration")
            .WithTests(ApplicationTests, "Features.Orders.Entities.OrderLineTests");

        FailureOf(new Rules(app).UnitTests_Should_LieInTheFolderOfTheClassTheyTest)
            .ShouldContain($"{ApplicationTests}.Features.Orders.Entities.OrderLineTests → starts with the name of no class it can test");
    }

    [Theory]
    [InlineData("Features.Orders.OrdererTests", "starts with the name of no class it can test")]
    [InlineData("Features.Orders.OrderSpecification", "isn't named <Class>Tests or <Class><Aspect>Tests")]
    public void UnitTestRule_ShouldNameTheTest_WhenItsNameTellsNoClass(
        string testClass,
        string violation)
    {
        var app = Orders().WithTests(DomainTests, testClass);

        FailureOf(new Rules(app).UnitTests_Should_LieInTheFolderOfTheClassTheyTest)
            .ShouldContain($"{DomainTests}.{testClass} → {violation}");
    }

    [Fact]
    public void UnitTestRule_ShouldLeaveOutCodeWithoutATest()
    {
        var app = Orders().WithTestCode(DomainTests, "Builders.OrderBuilder");

        Should.NotThrow(new Rules(app).UnitTests_Should_LieInTheFolderOfTheClassTheyTest);
    }

    [Fact]
    public void UnitTestRule_ShouldSkip_WhenNoUnitTestAssemblyIsThere()
    {
        var app = Orders().WithTests(IntegrationTests, "Migrations.OrderMigrationTests");

        Should.Throw<SkipException>(new Rules(app).UnitTests_Should_LieInTheFolderOfTheClassTheyTest);
    }

    [Theory]
    [InlineData("Features.Orders.CreateOrder.CreateOrderCommandTests", "the request")]
    [InlineData("Features.Orders.CreateOrder.CreateOrderEndpointTests", "its use case and an aspect")]
    [InlineData("Health.HealthEndpointsTests", "no request, in a folder of its subject")]
    [InlineData("ApplicationServiceRegistrationTests", "a class in its project's root")]
    [InlineData("Repositories.GetOrderRepositoryTests", "a class that only starts like a request")]
    public void OtherTestRule_ShouldPass_WhenTheTestLiesWithWhatItTests(
        string testClass,
        string what)
    {
        var app = Requests().WithTests(IntegrationTests, testClass);

        Should.NotThrow(new Rules(app).OtherTests_Should_LieInTheFolderOfWhatTheyTest, what);
    }

    [Theory]
    [InlineData("CreateOrderCommandTests")]
    [InlineData("CreateOrderEndpointTests")]
    [InlineData("Endpoints.Orders.CreateOrderEndpointTests")]
    [InlineData("Handlers.CreateOrderCommandHandlerTests")]
    public void OtherTestRule_ShouldNameTheRequestsFolder_WhenATestOfARequestLiesElsewhere(string testClass)
    {
        var app = Requests().WithTests(IntegrationTests, testClass);

        FailureOf(new Rules(app).OtherTests_Should_LieInTheFolderOfWhatTheyTest).ShouldContain(
            $"{IntegrationTests}.{testClass} → sends {Application}.Features.Orders.CreateOrder.CreateOrderCommand, so it belongs in Features/Orders/CreateOrder");
    }

    [Theory]
    [InlineData("HealthEndpointsTests")]
    [InlineData("CreateOrdersTests")]
    public void OtherTestRule_ShouldNameATestInTheRoot_WhenNothingItTestsLiesInARoot(string testClass)
    {
        var app = Requests().WithTests(IntegrationTests, testClass);

        FailureOf(new Rules(app).OtherTests_Should_LieInTheFolderOfWhatTheyTest)
            .ShouldContain($"{IntegrationTests}.{testClass} → lies in its project's root");
    }

    [Fact]
    public void UnitTestRule_ShouldAskForTheProjectsPartOfTheName_WhenTheClassIsOfAProjectBelowTheTestedOne()
    {
        var app = new SampleApp()
            .WithProject("Shop.Bus", "Runtime.Bus")
            .WithProject("Shop.Bus.Testing", "Hosts.BusTestHost")
            .WithTestsUsing(["Shop.Bus.Testing"], "Shop.Bus.UnitTests", "Testing.Hosts.BusTestHostTests", "Hosts.BusTestHostClockTests");

        var failure = FailureOf(new Rules(app).UnitTests_Should_LieInTheFolderOfTheClassTheyTest);

        failure.ShouldContain("BusTestHostClockTests → tests Shop.Bus.Testing.Hosts.BusTestHost, so it belongs in Testing/Hosts");
        failure.ShouldNotContain("BusTestHostTests →");
    }

    [Fact]
    public void UnitTestRule_ShouldTakeAnyFolder_WhenTheClassHasANamespaceThatIsntItsProjects()
    {
        var app = Orders()
            .WithProject("Shop.Orders.Contracts", "global::Shop.Messages.OrderShipped.OrderShippedMessage")
            .WithTestsUsing(["Shop.Orders.Contracts"], DomainTests, "Features.Orders.OrderShipped.OrderShippedMessageTests", "OrderShippedMessageJsonTests");

        var failure = FailureOf(new Rules(app).UnitTests_Should_LieInTheFolderOfTheClassTheyTest);

        failure.ShouldContain("OrderShippedMessageJsonTests → tests Shop.Messages.OrderShipped.OrderShippedMessage, so it belongs in that class' folder");
        failure.ShouldNotContain("OrderShippedMessageTests →");
    }

    [Fact]
    public void TestCodeRule_ShouldNameWhatIsntATest_InTheProjectsRoot()
    {
        var app = Orders()
            .WithTestCode(IntegrationTests, "OrderHostFixture", "Fixtures.OrderClock")
            .WithTests(DomainTests, "PriceClockTests");

        var failure = FailureOf(new Rules(app).TestCode_Should_LieInAFolderNamedByItsPurpose);

        failure.ShouldContain($"{IntegrationTests}.OrderHostFixture → isn't a test and lies in its project's root");
        failure.ShouldNotContain("OrderClock");
        failure.ShouldNotContain("PriceClockTests");
    }

    [Fact]
    public void TestCodeRule_ShouldNameTheTypeAndTheFolder_WhenTheFolderIsACatchAll()
    {
        var app = Orders().WithTestCode(DomainTests, "Features.Orders.TestUtils.Builders.OrderBuilder", "Fixtures.Clock");

        var failure = FailureOf(new Rules(app).TestCode_Should_LieInAFolderNamedByItsPurpose);

        failure.ShouldContain($"{DomainTests}.Features.Orders.TestUtils.Builders.OrderBuilder → lies in Features/Orders/TestUtils");
        failure.ShouldNotContain("Fixtures");
    }

    [Fact]
    public void TestCodeRule_ShouldPass_WhenTheTestedProjectHasTheSameFolder()
    {
        var app = new SampleApp()
            .WithProject(Application, "Features.Data.UpdateRawData.UpdateRawDataCommandHandler")
            .WithTests(ApplicationTests, "Features.Data.UpdateRawData.UpdateRawDataCommandHandlerTests");

        Should.NotThrow(new Rules(app).TestCode_Should_LieInAFolderNamedByItsPurpose);
    }

    [Fact]
    public void AListedClass_ShouldBeLeftOut()
    {
        const string testClass = "Features.Orders.OrderAssemblyLayoutsTests";
        var app = Orders().WithTests(DomainTests, testClass, "Features.Orders.Entities.OrderTests");
        var rules = new Rules(app, app.TypeOf($"{DomainTests}.{testClass}"));

        FailureOf(rules.UnitTests_Should_LieInTheFolderOfTheClassTheyTest).ShouldNotContain(testClass);
    }

    [Fact]
    public void AListedClass_ShouldBeNamed_WhenItKeepsTheRule()
    {
        var app = Orders().WithTests(DomainTests, "Features.Orders.OrderTests", "Features.Orders.Entities.OrderPriceTests");
        var kept = app.TypeOf($"{DomainTests}.Features.Orders.OrderTests");
        var broken = app.TypeOf($"{DomainTests}.Features.Orders.Entities.OrderPriceTests");

        var failure = FailureOf(new Rules(app, kept, broken).LeftOut_Should_NameOnlyClassesThatBreakTheRule);

        failure.ShouldContain($"{kept.FullName} → keeps the rule");
        failure.ShouldNotContain(broken.FullName!);
    }

    [Fact]
    public void WithoutAssemblies_TheRules_ShouldReadTheAppBesideTheirOwnTestAssembly()
    {
        // This project's own: its tests (this class among them) and the package they test.
        Should.NotThrow(new RulesOfThisAssembly().UnitTests_Should_LieInTheFolderOfTheClassTheyTest);
    }

    private static SampleApp Orders()
        => new SampleApp().WithProject(
            Domain,
            "PriceClock",
            "Features.Orders.Order",
            "Features.Orders.Entities.OrderLine",
            "Features.Orders.Services.IPriceRules");

    private static SampleApp Requests()
        => new SampleApp()
            .WithProject(
                Application,
                "ApplicationServiceRegistration",
                "Features.Orders.CreateOrder.CreateOrderCommand",
                "Features.Orders.CreateOrder.CreateOrderCommandHandler",
                "Features.Orders.GetOrder.GetOrderQuery")
            .WithProject(Persistence, "Repositories.GetOrderRepository")
            .WithProject(Presentation, "Endpoints.Orders.CreateOrderEndpoint");

    private static string FailureOf(Action rule)
        => Should.Throw<ShouldAssertException>(rule).Message;

    private sealed class Rules(
        SampleApp app,
        params Type[] leftOut)
        : ConventionalTestLayoutTests(app.Assemblies)
    {
        protected override IReadOnlyDictionary<Type, string> LeftOut { get; } = Listed(leftOut);

        private static Dictionary<Type, string> Listed(Type[] testClasses)
        {
            var listed = new Dictionary<Type, string>();
            foreach (var testClass in testClasses)
                listed.Add(testClass, "a reason");
            return listed;
        }
    }

    private sealed class RulesOfThisAssembly : ConventionalTestLayoutTests;
}
