using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Resrcify.SharedKernel.Abstractions.Authorization;
using Resrcify.SharedKernel.ArchitectureTesting.Tests;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.ArchitectureTesting.UnitTests.Tests;

/// <summary>The rules of <see cref="ConventionalEndpointAccessTests"/> on an app that keeps them and one that doesn't.</summary>
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class ConventionalEndpointAccessTestsTests
{
    [Fact]
    public async Task TheRules_Pass_WhenEveryEndpointSaysWhoMayCallIt_AndTheListsAreRight()
    {
        var rules = new KeepsTheRules();

        await Should.NotThrowAsync(rules.Endpoints_Should_SayWhoMayCallThem);
        await Should.NotThrowAsync(rules.OpenEndpoints_Should_BeListed);
        await Should.NotThrowAsync(rules.SignedInEndpoints_Should_BeListed);
        await Should.NotThrowAsync(rules.Lists_Should_NameOnlyEndpointsThatAreSo);
    }

    [Fact]
    public async Task TheFirstRule_NamesAnEndpointThatSaysNothing()
    {
        var failure = await MessageOfAsync(new BreaksTheRules().Endpoints_Should_SayWhoMayCallThem);

        failure.ShouldContain("GET /forgotten → doesn't say who may call it");
        failure.ShouldNotContain("GET /books");
    }

    [Fact]
    public async Task TheOpenRule_NamesAnUnlistedEndpoint_AndOneWhosePermissionProtectsNothing()
    {
        var failure = await MessageOfAsync(new BreaksTheRules().OpenEndpoints_Should_BeListed);

        failure.ShouldContain("GET /opening-hours → is open, and not in OpenEndpoints");
        failure.ShouldContain("DELETE /books/{id} → is open though it names books.delete: AllowAnonymous wins");
        failure.ShouldNotContain("/health");
    }

    [Fact]
    public async Task TheSignedInRule_NamesAnEndpointThatWantsOnlyALogin()
    {
        var failure = await MessageOfAsync(new BreaksTheRules().SignedInEndpoints_Should_BeListed);

        failure.ShouldContain("GET /me → lets in whoever is signed in, and isn't in SignedInEndpoints");
    }

    [Fact]
    public async Task TheListRule_NamesWhatIsNotSoAnyMore()
    {
        var failure = await MessageOfAsync(new BreaksTheRules().Lists_Should_NameOnlyEndpointsThatAreSo);

        failure.ShouldContain("GET /books → is no open endpoint: take it off the list");
        failure.ShouldContain("GET /gone → is no endpoint that wants only a login: take it off the list");
        failure.ShouldNotContain("/health");
    }

    [Fact]
    public async Task AnAppWithoutEndpoints_ShouldFailEveryRule_InsteadOfPassingUnchecked()
    {
        var rules = new MapsNothing();

        (await MessageOfAsync(rules.Endpoints_Should_SayWhoMayCallThem))
            .ShouldContain("The app has no endpoints, so nothing was checked");
        (await MessageOfAsync(rules.OpenEndpoints_Should_BeListed))
            .ShouldContain("The app has no endpoints, so nothing was checked");
    }

    [Fact]
    public async Task TheApp_ShouldBeBuiltOnce_ForAllRulesOfAClass()
    {
        // xUnit makes an instance of the class for each rule.
        await new BuiltOnce().Endpoints_Should_SayWhoMayCallThem();
        await new BuiltOnce().OpenEndpoints_Should_BeListed();

        BuiltOnce.Builds.ShouldBe(1);
    }

    // Not Should.ThrowAsync: a failed assertion goes through it.
    private static async Task<string> MessageOfAsync(Func<Task> rule)
        => (await Record.ExceptionAsync(rule)).ShouldBeOfType<ShouldAssertException>().Message;

    private static EndpointAccess Endpoint(
        string name,
        EndpointAccessKind kind,
        params string[] permissions)
        => new(name, kind, permissions);

    private sealed class KeepsTheRules
        : ConventionalEndpointAccessTests
    {
        protected override IReadOnlyCollection<string> OpenEndpoints { get; } = ["any /Health"];

        protected override IReadOnlyCollection<string> SignedInEndpoints { get; } = ["GET /me"];

        protected override Task<IReadOnlyList<EndpointAccess>> EndpointsAsync()
            => Task.FromResult<IReadOnlyList<EndpointAccess>>(
            [
                Endpoint("ANY /health", EndpointAccessKind.Open),
                Endpoint("GET /me", EndpointAccessKind.SignedIn),
                Endpoint("GET /books", EndpointAccessKind.Permission, "books.read"),
                Endpoint("DELETE /books", EndpointAccessKind.Policy),
            ]);
    }

    private sealed class BreaksTheRules
        : ConventionalEndpointAccessTests
    {
        protected override IReadOnlyCollection<string> OpenEndpoints { get; } = ["ANY /health", "GET /books"];

        protected override IReadOnlyCollection<string> SignedInEndpoints { get; } = ["GET /gone"];

        protected override Task<IReadOnlyList<EndpointAccess>> EndpointsAsync()
            => Task.FromResult<IReadOnlyList<EndpointAccess>>(
            [
                Endpoint("ANY /health", EndpointAccessKind.Open),
                Endpoint("GET /opening-hours", EndpointAccessKind.Open),
                Endpoint("DELETE /books/{id}", EndpointAccessKind.Open, "books.delete"),
                Endpoint("GET /me", EndpointAccessKind.SignedIn),
                Endpoint("GET /books", EndpointAccessKind.Permission, "books.read"),
                Endpoint("GET /forgotten", EndpointAccessKind.Unstated),
            ]);
    }

    private sealed class MapsNothing
        : ConventionalEndpointAccessTests
    {
        protected override Task<IReadOnlyList<EndpointAccess>> EndpointsAsync()
            => Task.FromResult<IReadOnlyList<EndpointAccess>>([]);
    }

    private sealed class BuiltOnce
        : ConventionalEndpointAccessTests
    {
        private static int s_builds;

        public static int Builds
            => Volatile.Read(ref s_builds);

        protected override Task<IReadOnlyList<EndpointAccess>> EndpointsAsync()
        {
            Interlocked.Increment(ref s_builds);
            return Task.FromResult<IReadOnlyList<EndpointAccess>>(
                [Endpoint("GET /books", EndpointAccessKind.Permission, "books.read")]);
        }
    }
}
