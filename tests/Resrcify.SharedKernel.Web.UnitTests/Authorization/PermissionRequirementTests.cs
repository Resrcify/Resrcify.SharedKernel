using System;
using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Authorization;
using Resrcify.SharedKernel.Web.Authorization;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Web.UnitTests.Authorization;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class PermissionRequirementTests
{
    [Theory]
    [InlineData]
    [InlineData("")]
    [InlineData("orders.read", " ")]
    public void ARequirementWithoutAName_ShouldBeRefused(params string[] permissions)
        => Should.Throw<ArgumentException>(() => new PermissionRequirement(permissions));

    [Fact]
    public void AnAttribute_ShouldAskForItsPermissions_AsTheRequirementOfItsEndpoint()
    {
        var attribute = new RequirePermissionAttribute("orders.read", "orders.write");

        var requirement = attribute.GetRequirements().ShouldHaveSingleItem().ShouldBeOfType<PermissionRequirement>();

        requirement.Permissions.ShouldBe(["orders.read", "orders.write"]);
        attribute.Permissions.ShouldBe(["orders.read", "orders.write"]);
        requirement.ToString().ShouldBe("PermissionRequirement: the caller needs orders.read or orders.write");
    }

    [Fact]
    public void AnAttribute_ShouldTakeNoPolicyAndNoRoles()
    {
        IAuthorizeData attribute = new RequirePermissionAttribute("orders.read");

        Should.Throw<NotSupportedException>(() => attribute.Policy = "Admins");
        Should.Throw<NotSupportedException>(() => attribute.Roles = "admin");
    }
}
