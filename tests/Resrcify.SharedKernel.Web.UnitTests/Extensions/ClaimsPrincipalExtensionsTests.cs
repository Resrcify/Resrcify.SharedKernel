using System;
using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using Resrcify.SharedKernel.Results.Primitives;
using Resrcify.SharedKernel.Web.Extensions;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Web.UnitTests.Extensions;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public class ClaimsPrincipalExtensionsTests
{
    [Fact]
    public void GetUserId_ShouldReturnUserId_WhenClaimExistsAndIsValidGuid()
    {
        // Arrange
        var guid = Guid.NewGuid();
        var claimsPrincipal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, guid.ToString())
        ]));

        // Act
        var result = claimsPrincipal.GetUserId();

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBe(guid);
    }

    [Fact]
    public void GetUserId_ShouldReturnFailure_WhenClaimIsMissing()
    {
        // Arrange
        var claimsPrincipal = new ClaimsPrincipal(new ClaimsIdentity());

        // Act
        var result = claimsPrincipal.GetUserId();

        // Assert
        result.IsFailure.ShouldBeTrue();
        result.Errors.ShouldContain(ClaimsPrincipalExtensions.MissingUserIdClaim);
        result.Errors[0].Type.ShouldBe(ErrorType.Unauthorized);
    }

    [Fact]
    public void GetUserId_ShouldReturnFailure_WhenClaimIsNotAGuid()
    {
        // Arrange
        var claimsPrincipal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, "not-a-guid")
        ]));

        // Act
        var result = claimsPrincipal.GetUserId();

        // Assert
        result.IsFailure.ShouldBeTrue();
        result.Errors.ShouldContain(ClaimsPrincipalExtensions.MissingUserIdClaim);
        result.Errors[0].Type.ShouldBe(ErrorType.Unauthorized);
    }

    [Fact]
    public void GetUserId_ShouldReturnTheId_WhenTheSignInServiceWritesAnotherKind()
    {
        var user = SignedInWith(ClaimTypes.NameIdentifier, "auth|42");

        user.GetUserId<string>().Value.ShouldBe("auth|42");
        user.GetUserId<int>().IsFailure.ShouldBeTrue();
        SignedInWith(ClaimTypes.NameIdentifier, "42").GetUserId<int>().Value.ShouldBe(42);
    }

    [Fact]
    public void GetUserId_ShouldReadTheTokensOwnName_WhenItsClaimsAreNotMapped()
        => SignedInWith("sub", "user-1").GetUserId<string>().Value.ShouldBe("user-1");

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void GetUserId_ShouldReturnFailure_WhenTheIdIsBlank(string id)
        => SignedInWith(ClaimTypes.NameIdentifier, id)
            .GetUserId<string>().Errors.ShouldBe([ClaimsPrincipalExtensions.MissingUserIdClaim]);

    private static ClaimsPrincipal SignedInWith(
        string claimType,
        string id)
        => new(new ClaimsIdentity([new Claim(claimType, id)], "Test"));
}
