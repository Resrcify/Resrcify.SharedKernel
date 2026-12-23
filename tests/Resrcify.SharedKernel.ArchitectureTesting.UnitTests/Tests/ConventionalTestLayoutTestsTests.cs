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
    private const string Domain = "Titan.Shard.Domain";
    private const string Application = "Titan.Shard.Application";
    private const string Persistence = "Titan.Shard.Persistence";
    private const string Presentation = "Titan.Shard.Presentation";
    private const string DomainTests = "Titan.Shard.Domain.UnitTests";
    private const string ApplicationTests = "Titan.Shard.Application.UnitTests";
    private const string IntegrationTests = "Titan.Shard.IntegrationTests";

    [Theory]
    [InlineData("Features.Shards.Entities.ShardMemberTests", "a class")]
    [InlineData("Features.Shards.Entities.ShardMemberRankTests", "a class and an aspect")]
    [InlineData("Features.Shards.ShardTests", "a class whose name another one starts with")]
    [InlineData("Features.Shards.Services.PayoutRulesTests", "an interface without its I")]
    [InlineData("PayoutClockTests", "a class in its project's root")]
    public void UnitTestRule_ShouldPass_WhenTheTestLiesWhereItsClassDoes(
        string testClass,
        string what)
    {
        var app = Shards().WithTests(DomainTests, testClass);

        Should.NotThrow(new Rules(app).UnitTests_Should_LieInTheFolderOfTheClassTheyTest, what);
    }

    [Fact]
    public void UnitTestRule_ShouldNameTheTestItsClassAndTheFolder_WhenItLiesElsewhere()
    {
        var app = Shards().WithTests(DomainTests, "Features.Shards.ShardMemberRankTests");

        FailureOf(new Rules(app).UnitTests_Should_LieInTheFolderOfTheClassTheyTest).ShouldContain(
            $"{DomainTests}.Features.Shards.ShardMemberRankTests → tests {Domain}.Features.Shards.Entities.ShardMember, so it belongs in Features/Shards/Entities");
    }

    [Fact]
    public void UnitTestRule_ShouldNameTheProjectsRoot_WhenTheClassLiesThere()
    {
        var app = Shards().WithTests(DomainTests, "Features.Shards.PayoutClockTests");

        FailureOf(new Rules(app).UnitTests_Should_LieInTheFolderOfTheClassTheyTest)
            .ShouldContain($"tests {Domain}.PayoutClock, so it belongs in its project's root");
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
        var app = Shards()
            .WithProject(Application, "ApplicationServiceRegistration")
            .WithTestsUsing([Domain], ApplicationTests, "Features.Shards.Entities.ShardMemberTests");

        Should.NotThrow(new Rules(app).UnitTests_Should_LieInTheFolderOfTheClassTheyTest);
    }

    [Fact]
    public void UnitTestRule_ShouldNotTakeAClassOfAnotherProject_WhenTheTestsDontUseIt()
    {
        var app = Shards()
            .WithProject(Application, "ApplicationServiceRegistration")
            .WithTests(ApplicationTests, "Features.Shards.Entities.ShardMemberTests");

        FailureOf(new Rules(app).UnitTests_Should_LieInTheFolderOfTheClassTheyTest)
            .ShouldContain($"{ApplicationTests}.Features.Shards.Entities.ShardMemberTests → starts with the name of no class it can test");
    }

    [Theory]
    [InlineData("Features.Shards.SharderTests", "starts with the name of no class it can test")]
    [InlineData("Features.Shards.ShardSpecification", "isn't named <Class>Tests or <Class><Aspect>Tests")]
    public void UnitTestRule_ShouldNameTheTest_WhenItsNameTellsNoClass(
        string testClass,
        string violation)
    {
        var app = Shards().WithTests(DomainTests, testClass);

        FailureOf(new Rules(app).UnitTests_Should_LieInTheFolderOfTheClassTheyTest)
            .ShouldContain($"{DomainTests}.{testClass} → {violation}");
    }

    [Fact]
    public void UnitTestRule_ShouldLeaveOutCodeWithoutATest()
    {
        var app = Shards().WithTestCode(DomainTests, "Builders.ShardBuilder");

        Should.NotThrow(new Rules(app).UnitTests_Should_LieInTheFolderOfTheClassTheyTest);
    }

    [Fact]
    public void UnitTestRule_ShouldSkip_WhenNoUnitTestAssemblyIsThere()
    {
        var app = Shards().WithTests(IntegrationTests, "Migrations.ShardMigrationTests");

        Should.Throw<SkipException>(new Rules(app).UnitTests_Should_LieInTheFolderOfTheClassTheyTest);
    }

    [Theory]
    [InlineData("Features.Shards.CreateShard.CreateShardCommandTests", "the request")]
    [InlineData("Features.Shards.CreateShard.CreateShardEndpointTests", "its use case and an aspect")]
    [InlineData("Health.HealthEndpointsTests", "no request, in a folder of its subject")]
    [InlineData("ApplicationServiceRegistrationTests", "a class in its project's root")]
    [InlineData("Repositories.GetShardRepositoryTests", "a class that only starts like a request")]
    public void OtherTestRule_ShouldPass_WhenTheTestLiesWithWhatItTests(
        string testClass,
        string what)
    {
        var app = Requests().WithTests(IntegrationTests, testClass);

        Should.NotThrow(new Rules(app).OtherTests_Should_LieInTheFolderOfWhatTheyTest, what);
    }

    [Theory]
    [InlineData("CreateShardCommandTests")]
    [InlineData("CreateShardEndpointTests")]
    [InlineData("Endpoints.Shards.CreateShardEndpointTests")]
    [InlineData("Handlers.CreateShardCommandHandlerTests")]
    public void OtherTestRule_ShouldNameTheRequestsFolder_WhenATestOfARequestLiesElsewhere(string testClass)
    {
        var app = Requests().WithTests(IntegrationTests, testClass);

        FailureOf(new Rules(app).OtherTests_Should_LieInTheFolderOfWhatTheyTest).ShouldContain(
            $"{IntegrationTests}.{testClass} → sends {Application}.Features.Shards.CreateShard.CreateShardCommand, so it belongs in Features/Shards/CreateShard");
    }

    [Theory]
    [InlineData("HealthEndpointsTests")]
    [InlineData("CreateShardsTests")]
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
            .WithProject("Titan.Bus", "Runtime.Bus")
            .WithProject("Titan.Bus.Testing", "Hosts.BusTestHost")
            .WithTestsUsing(["Titan.Bus.Testing"], "Titan.Bus.UnitTests", "Testing.Hosts.BusTestHostTests", "Hosts.BusTestHostClockTests");

        var failure = FailureOf(new Rules(app).UnitTests_Should_LieInTheFolderOfTheClassTheyTest);

        failure.ShouldContain("BusTestHostClockTests → tests Titan.Bus.Testing.Hosts.BusTestHost, so it belongs in Testing/Hosts");
        failure.ShouldNotContain("BusTestHostTests →");
    }

    [Fact]
    public void UnitTestRule_ShouldTakeAnyFolder_WhenTheClassHasANamespaceThatIsntItsProjects()
    {
        var app = Shards()
            .WithProject("Titan.Shard.Contracts", "global::Titan.Messages.PayoutRotated.PayoutRotatedMessage")
            .WithTestsUsing(["Titan.Shard.Contracts"], DomainTests, "Features.Shards.PayoutRotated.PayoutRotatedMessageTests", "PayoutRotatedMessageJsonTests");

        var failure = FailureOf(new Rules(app).UnitTests_Should_LieInTheFolderOfTheClassTheyTest);

        failure.ShouldContain("PayoutRotatedMessageJsonTests → tests Titan.Messages.PayoutRotated.PayoutRotatedMessage, so it belongs in that class' folder");
        failure.ShouldNotContain("PayoutRotatedMessageTests →");
    }

    [Fact]
    public void TestCodeRule_ShouldNameWhatIsntATest_InTheProjectsRoot()
    {
        var app = Shards()
            .WithTestCode(IntegrationTests, "ShardHostFixture", "Fixtures.ShardClock")
            .WithTests(DomainTests, "PayoutClockTests");

        var failure = FailureOf(new Rules(app).TestCode_Should_LieInAFolderNamedByItsPurpose);

        failure.ShouldContain($"{IntegrationTests}.ShardHostFixture → isn't a test and lies in its project's root");
        failure.ShouldNotContain("ShardClock");
        failure.ShouldNotContain("PayoutClockTests");
    }

    [Fact]
    public void TestCodeRule_ShouldNameTheTypeAndTheFolder_WhenTheFolderIsACatchAll()
    {
        var app = Shards().WithTestCode(DomainTests, "Features.Shards.TestUtils.Builders.ShardBuilder", "Fixtures.Clock");

        var failure = FailureOf(new Rules(app).TestCode_Should_LieInAFolderNamedByItsPurpose);

        failure.ShouldContain($"{DomainTests}.Features.Shards.TestUtils.Builders.ShardBuilder → lies in Features/Shards/TestUtils");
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
        const string testClass = "Features.Shards.ShardAssemblyLayoutsTests";
        var app = Shards().WithTests(DomainTests, testClass, "Features.Shards.Entities.ShardTests");
        var rules = new Rules(app, app.TypeOf($"{DomainTests}.{testClass}"));

        FailureOf(rules.UnitTests_Should_LieInTheFolderOfTheClassTheyTest).ShouldNotContain(testClass);
    }

    [Fact]
    public void AListedClass_ShouldBeNamed_WhenItKeepsTheRule()
    {
        var app = Shards().WithTests(DomainTests, "Features.Shards.ShardTests", "Features.Shards.Entities.ShardRankTests");
        var kept = app.TypeOf($"{DomainTests}.Features.Shards.ShardTests");
        var broken = app.TypeOf($"{DomainTests}.Features.Shards.Entities.ShardRankTests");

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

    private static SampleApp Shards()
        => new SampleApp().WithProject(
            Domain,
            "PayoutClock",
            "Features.Shards.Shard",
            "Features.Shards.Entities.ShardMember",
            "Features.Shards.Services.IPayoutRules");

    private static SampleApp Requests()
        => new SampleApp()
            .WithProject(
                Application,
                "ApplicationServiceRegistration",
                "Features.Shards.CreateShard.CreateShardCommand",
                "Features.Shards.CreateShard.CreateShardCommandHandler",
                "Features.Shards.GetShard.GetShardQuery")
            .WithProject(Persistence, "Repositories.GetShardRepository")
            .WithProject(Presentation, "Endpoints.Shards.CreateShardEndpoint");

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
