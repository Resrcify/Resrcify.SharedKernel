using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Resrcify.SharedKernel.Web.Authorization;
using Resrcify.SharedKernel.Web.Extensions;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Web.UnitTests.Extensions;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class EndpointPermissionServiceCollectionExtensionsTests
{
    [Fact]
    public void TheSection_ShouldBeBound()
    {
        var options = OptionsFrom(new()
        {
            ["EndpointPermissions:ClaimTypes:0"] = "permissions",
            ["EndpointPermissions:ClaimTypes:1"] = "roles",
            ["EndpointPermissions:SpaceSeparatedClaimTypes:0"] = "permissions",
        });

        options.ClaimTypes.ShouldBe(["permissions", "roles"]);
        options.SpaceSeparatedClaimTypes.ShouldBe(["permissions"]);
    }

    [Fact]
    public void ABlankClaimType_ShouldFailValidation()
        => Should.Throw<OptionsValidationException>(() => OptionsFrom(new() { ["EndpointPermissions:ClaimTypes:0"] = " " }))
            .Message.ShouldContain("EndpointPermissions: a claim type can't be blank.");

    private static EndpointPermissionOptions OptionsFrom(Dictionary<string, string?> settings)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddEndpointPermissions(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<EndpointPermissionOptions>>().Value;
    }
}
