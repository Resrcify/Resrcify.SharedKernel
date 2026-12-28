using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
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

    [Theory]
    [InlineData(null, EndpointPermissionMode.Refuse)]
    [InlineData("Refuse", EndpointPermissionMode.Refuse)]
    [InlineData("count", EndpointPermissionMode.Count)]
    public void TheMode_ShouldBeRefuse_UnlessTheSectionSaysCount(
        string? configured,
        EndpointPermissionMode mode)
        => OptionsFrom(new() { ["EndpointPermissions:Mode"] = configured }).Mode.ShouldBe(mode);

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("3")]
    [InlineData("Refuse,Count")]
    public async Task AModeThatIsNeither_ShouldStopTheStart(string configured)
        => (await Should.ThrowAsync<OptionsValidationException>(() => StartAsync(configured)))
            .Message.ShouldContain("EndpointPermissions: Mode is Refuse or Count.");

    [Theory]
    [InlineData("Off")]
    [InlineData("")]
    public async Task AModeThatIsNoModeAtAll_ShouldStopTheStart(string configured)
        => await Should.ThrowAsync<Exception>(() => StartAsync(configured));

    private static async Task StartAsync(string mode)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["EndpointPermissions:Mode"] = mode });
        builder.Services.AddLogging();
        builder.Services.AddEndpointPermissions(builder.Configuration);
        using var host = builder.Build();
        await host.StartAsync(TestContext.Current.CancellationToken);
    }

    private static EndpointPermissionOptions OptionsFrom(Dictionary<string, string?> settings)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddEndpointPermissions(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<EndpointPermissionOptions>>().Value;
    }
}
