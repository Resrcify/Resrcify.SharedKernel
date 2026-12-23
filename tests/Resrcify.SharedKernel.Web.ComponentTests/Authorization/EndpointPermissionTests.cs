using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Web.ComponentTests.Library;
using Resrcify.SharedKernel.Web.ComponentTests.SignIn;
using Resrcify.SharedKernel.Web.Extensions;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Web.ComponentTests.Authorization;

/// <summary>Who gets in where, with a sign-in service that calls its permission claim something of its own.</summary>
[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit requires public test classes for discovery.")]
public sealed class EndpointPermissionTests
{
    private const string Books = "/books/7";

    [Theory]
    [InlineData("GET", Books, "books.read", HttpStatusCode.OK)]
    [InlineData("GET", Books, "loans.write", HttpStatusCode.Forbidden)]
    [InlineData("GET", Books, null, HttpStatusCode.Unauthorized)]
    [InlineData("POST", "/loans", "library.manage", HttpStatusCode.OK)]
    [InlineData("GET", "/members", "members.read", HttpStatusCode.OK)]
    [InlineData("GET", "/members", "members.write", HttpStatusCode.Forbidden)]
    [InlineData("DELETE", "/members/1", "members.read", HttpStatusCode.Forbidden)]
    [InlineData("DELETE", "/members/1", "members.read,members.write", HttpStatusCode.OK)]
    [InlineData("GET", "/opening-hours", null, HttpStatusCode.OK)]
    [InlineData("GET", "/health", null, HttpStatusCode.OK)]
    [InlineData("GET", "/health/live", null, HttpStatusCode.OK)]
    [InlineData("GET", "/openapi/v1.json", null, HttpStatusCode.OK)]
    [InlineData("GET", "/nowhere", null, HttpStatusCode.NotFound)]
    [InlineData("PUT", Books, null, HttpStatusCode.MethodNotAllowed)]
    public async Task AnEndpoint_ShouldLetInWhoeverHasItsPermission(
        string method,
        string path,
        string? permissions,
        HttpStatusCode expected)
    {
        using var signIn = new SignInService();
        await using var library = await LibraryApp.StartAsync(signIn);

        using var response = await library.CallAsync(path, TokenWith(signIn, permissions), new HttpMethod(method));

        response.StatusCode.ShouldBe(expected);
    }

    [Theory]
    [InlineData("Books.Read")]
    [InlineData("books.read.all")]
    [InlineData("books")]
    [InlineData("not books.read")]
    [InlineData("books.read ")]
    [InlineData("*")]
    public async Task APermissionThatOnlyLooksLikeIt_ShouldNotBeEnough(string permission)
    {
        using var signIn = new SignInService();
        await using var library = await LibraryApp.StartAsync(signIn);

        using var response = await library.CallAsync(Books, TokenWith(signIn, permission));

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task APermissionInAClaimNobodyNamed_ShouldNotBeEnough()
    {
        using var signIn = new SignInService();
        await using var library = await LibraryApp.StartAsync(signIn);
        var claims = AccessToken.Claims();
        claims["scope"] = "books.read";
        claims["roles"] = new[] { "books.read" };

        using var response = await library.CallAsync(Books, signIn.Sign(claims));

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData(null, HttpStatusCode.Unauthorized, "Bearer", ErrorCodes.Authorization.NotSignedIn)]
    [InlineData("loans.write", HttpStatusCode.Forbidden, "Bearer error=\"insufficient_scope\"", ErrorCodes.Authorization.PermissionMissing)]
    public async Task ARefusal_ShouldBeAnsweredAsTheStandardSays_WithProblemDetails(
        string? permission,
        HttpStatusCode status,
        string challenge,
        string code)
    {
        using var signIn = new SignInService();
        await using var library = await LibraryApp.StartAsync(signIn);

        using var response = await library.CallAsync(Books, TokenWith(signIn, permission));

        response.StatusCode.ShouldBe(status);
        response.Headers.WwwAuthenticate.ToString().ShouldBe(challenge);
        var result = await response.ToResultAsync(cancellationToken: TestContext.Current.CancellationToken);
        result.Errors.ShouldHaveSingleItem().Code.ShouldBe(code);
    }

    [Fact]
    public async Task AForgottenEndpoint_ShouldBeRefusedToEverybody_UntilItSaysWhoMayCallIt()
    {
        using var signIn = new SignInService();
        await using var library = await LibraryApp.StartAsync(
            signIn,
            map: app => app.MapGet("/fines", () => "everybody's fines"));

        using var nobody = await library.CallAsync("/fines");
        using var somebody = await library.CallAsync("/fines", TokenWith(signIn, "books.read,library.manage"));

        nobody.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        somebody.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData(Books, HttpStatusCode.OK)]
    [InlineData("/fines", HttpStatusCode.OK)]
    [InlineData("/members", HttpStatusCode.OK)]
    [InlineData("/stocktaking", HttpStatusCode.Unauthorized)]
    [InlineData("/nowhere", HttpStatusCode.NotFound)]
    public async Task Counting_ShouldLetInACallerWithoutALogin_ExceptWhereARoleIsAskedFor(
        string path,
        HttpStatusCode expected)
    {
        using var signIn = new SignInService();
        await using var library = await LibraryApp.StartAsync(
            signIn,
            LibraryApp.OnlyCounting(),
            map: app => app.MapGet("/fines", () => "everybody's fines"));

        using var response = await library.CallAsync(path);

        response.StatusCode.ShouldBe(expected);
    }

    [Fact]
    public async Task Counting_ShouldNotOpenARoleProtectedEndpoint_ToACallerWithAnotherRole()
    {
        using var signIn = new SignInService();
        await using var library = await LibraryApp.StartAsync(signIn, LibraryApp.OnlyCounting());
        var visitor = AccessToken.Claims();
        visitor["role"] = "visitor";
        var librarian = AccessToken.Claims();
        librarian["role"] = "librarian";

        using var refused = await library.CallAsync("/stocktaking", signIn.Sign(visitor));
        using var allowed = await library.CallAsync("/stocktaking", signIn.Sign(librarian));

        refused.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        allowed.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    // Without permissions: no login at all.
    private static string? TokenWith(
        SignInService signIn,
        string? permissions)
    {
        if (permissions is null)
            return null;

        var claims = AccessToken.Claims();
        claims[SignInService.PermissionClaim] = permissions.Split(',');
        return signIn.Sign(claims);
    }
}
