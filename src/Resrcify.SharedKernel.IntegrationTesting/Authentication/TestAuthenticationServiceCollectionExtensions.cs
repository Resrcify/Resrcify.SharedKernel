using System;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.DependencyInjection;

namespace Resrcify.SharedKernel.IntegrationTesting.Authentication;

/// <summary>
/// Signs a test host's requests in from headers instead of a token (<see cref="TestAuthentication"/>, written by
/// <see cref="TestUser"/>): the service's endpoints, policies and <c>GetUserId</c> run as they do in production, against
/// a user the test names, with no identity provider.
/// </summary>
public static class TestAuthenticationServiceCollectionExtensions
{
    /// <summary>
    /// Adds the test scheme (<see cref="TestAuthentication.SchemeName"/>) and makes it the default for authenticating,
    /// challenging and forbidding, over the service's own (its JWT bearer scheme): call it from the fixture's
    /// <c>ConfigureTestServices</c>. A policy naming a scheme of its own still asks that scheme.
    /// </summary>
    /// <param name="services">The test host's services.</param>
    /// <param name="configure">Sets the claim types roles and permissions are given as, to match the service's.</param>
    /// <example>
    /// <code>
    /// protected override void ConfigureTestServices(IServiceCollection services)
    ///     =&gt; services.AddTestAuthentication();
    ///
    /// // In a test.
    /// var client = host.CreateClient().SignedInAs(new TestUser("user-1") { Roles = ["Admin"] });
    /// </code>
    /// </example>
    public static AuthenticationBuilder AddTestAuthentication(
        this IServiceCollection services,
        Action<TestAuthenticationOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        var builder = services
            .AddAuthentication()
            .AddScheme<TestAuthenticationOptions, TestAuthenticationHandler>(
                TestAuthentication.SchemeName,
                options => configure?.Invoke(options));
        // After every Configure, the service's own included: the test scheme is the default whatever the service set.
        services.PostConfigure<AuthenticationOptions>(options =>
        {
            options.DefaultScheme = TestAuthentication.SchemeName;
            options.DefaultAuthenticateScheme = TestAuthentication.SchemeName;
            options.DefaultChallengeScheme = TestAuthentication.SchemeName;
            options.DefaultForbidScheme = TestAuthentication.SchemeName;
        });
        return builder;
    }
}
