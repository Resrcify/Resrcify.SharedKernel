using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using Resrcify.SharedKernel.Web.Authorization;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Web.UnitTests.Authorization;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class PermissionClaimsTests
{
    [Theory]
    [InlineData("orders.read", true)]
    [InlineData("orders.write orders.read", true)]
    [InlineData("  orders.read  ", true)]
    [InlineData("orders.write", false)]
    [InlineData("orders.readonly", false)]
    [InlineData("Orders.Read", false)]
    [InlineData("orders.write,orders.read", false)]
    [InlineData("", false)]
    public void TheScopeClaim_ShouldBeReadAsTheStandardSays_WhenNothingIsConfigured(
        string scope,
        bool expected)
        => new PermissionClaims(new EndpointPermissionOptions())
            .HoldAnyOf(SignedIn(new Claim("scope", scope)), ["orders.read"])
            .ShouldBe(expected);

    [Fact]
    public void ARepeatedClaim_ShouldHoldOnePermissionAValue()
    {
        var claims = new PermissionClaims(new EndpointPermissionOptions { ClaimTypes = { "entitlements" } });
        var user = SignedIn(new Claim("entitlements", "orders.write"), new Claim("entitlements", "orders.read"));

        claims.HoldAnyOf(user, ["orders.read"]).ShouldBeTrue();
        claims.HoldAnyOf(user, ["orders.delete"]).ShouldBeFalse();
        claims.HoldAnyOf(user, ["orders.delete", "orders.write"]).ShouldBeTrue("any one of the permissions is enough");
    }

    [Fact]
    public void AValueWithSpaces_ShouldBeOnePermission_OutsideTheSpaceSeparatedClaims()
    {
        var claims = new PermissionClaims(new EndpointPermissionOptions { ClaimTypes = { "roles" } });
        var user = SignedIn(new Claim("roles", "not admin"));

        claims.HoldAnyOf(user, ["admin"]).ShouldBeFalse();
        claims.HoldAnyOf(user, ["not admin"]).ShouldBeTrue();
    }

    [Fact]
    public void AnotherClaim_ShouldBeSplitAtSpaces_OnlyWhenTheServiceSaysSo()
    {
        var claims = new PermissionClaims(new EndpointPermissionOptions
        {
            ClaimTypes = { "grants" },
            SpaceSeparatedClaimTypes = { "grants" },
        });

        claims.HoldAnyOf(SignedIn(new Claim("grants", "orders.write orders.read")), ["orders.read"]).ShouldBeTrue();
    }

    [Fact]
    public void AClaimTheServiceDidNotName_ShouldGiveNoPermission()
    {
        var claims = new PermissionClaims(new EndpointPermissionOptions { ClaimTypes = { "entitlements" } });

        claims.HoldAnyOf(SignedIn(new Claim("scope", "orders.read")), ["orders.read"]).ShouldBeFalse();
    }

    [Fact]
    public void AClaimRenamedByItsScheme_ShouldStillBeFoundByTheTokensName()
    {
        var claims = new PermissionClaims(new EndpointPermissionOptions { ClaimTypes = { "roles" } });
        var renamed = new Claim(ClaimTypes.Role, "orders.read");
        renamed.Properties["http://schemas.xmlsoap.org/ws/2005/05/identity/claimproperties/ShortTypeName"] = "roles";

        claims.HoldAnyOf(SignedIn(renamed), ["orders.read"]).ShouldBeTrue();
    }

    [Fact]
    public void AnIdentityThatIsNotSignedIn_ShouldGiveNoPermission()
    {
        var claims = new PermissionClaims(new EndpointPermissionOptions());
        var unsigned = new ClaimsPrincipal(new ClaimsIdentity([new Claim("scope", "orders.read")]));

        claims.HoldAnyOf(unsigned, ["orders.read"]).ShouldBeFalse();
    }

    private static ClaimsPrincipal SignedIn(params IEnumerable<Claim> claims)
        => new(new ClaimsIdentity(claims, authenticationType: "test"));
}
