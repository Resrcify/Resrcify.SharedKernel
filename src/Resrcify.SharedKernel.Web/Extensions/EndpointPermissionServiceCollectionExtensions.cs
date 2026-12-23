using System;
using System.Linq;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Resrcify.SharedKernel.Web.Authorization;

namespace Resrcify.SharedKernel.Web.Extensions;

/// <summary>
/// Checks each endpoint's permission (<c>RequirePermission(...)</c>) with ASP.NET Core's own authorization, whatever
/// signed the caller in: an access token (<c>AddJwtBearerAuthentication</c>), a cookie, an API key.
/// </summary>
/// <example>
/// <code>
/// builder.Services.AddJwtBearerAuthentication(builder.Configuration);
/// builder.Services.AddEndpointPermissions(builder.Configuration);
///
/// app.MapGet("/orders/{id}", GetOrder).RequirePermission("orders.read");
/// </code>
/// </example>
public static class EndpointPermissionServiceCollectionExtensions
{
    /// <summary>
    /// Registers the check with the options of the <paramref name="sectionName"/> section, validated when the host starts.
    /// </summary>
    /// <param name="services">The service's container.</param>
    /// <param name="configuration">The configuration holding the section.</param>
    /// <param name="sectionName">The section; <see cref="EndpointPermissionOptions.SectionName"/> unless given.</param>
    /// <returns>The authorization builder, for policies of the service's own.</returns>
    public static AuthorizationBuilder AddEndpointPermissions(
        this IServiceCollection services,
        IConfiguration configuration,
        string sectionName = EndpointPermissionOptions.SectionName)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionName);
        return services.AddEndpointPermissions(options => configuration.GetSection(sectionName).Bind(options), sectionName);
    }

    /// <summary>Registers the check with the options <paramref name="configure"/> sets, validated when the host starts.</summary>
    /// <param name="services">The service's container.</param>
    /// <param name="configure">Changes the options' defaults.</param>
    /// <returns>The authorization builder, for policies of the service's own.</returns>
    public static AuthorizationBuilder AddEndpointPermissions(
        this IServiceCollection services,
        Action<EndpointPermissionOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.AddEndpointPermissions(configure ?? (_ => { }), EndpointPermissionOptions.SectionName);
    }

    private static AuthorizationBuilder AddEndpointPermissions(
        this IServiceCollection services,
        Action<EndpointPermissionOptions> configure,
        string sectionName)
    {
        services
            .AddOptions<EndpointPermissionOptions>()
            .Configure(configure)
            .Validate(
                options => !options.ClaimTypes.Concat(options.SpaceSeparatedClaimTypes).Any(string.IsNullOrWhiteSpace),
                $"{sectionName}: a claim type can't be blank.")
            .ValidateOnStart();

        var authorization = services.AddAuthorizationBuilder();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAuthorizationHandler, EndpointPermissionHandler>());

        // After every Configure, the service's own included: the policies are made from its default policy.
        services
            .AddOptions<AuthorizationOptions>()
            .PostConfigure(EndpointPermissionPolicies.AddTo);
        return authorization;
    }
}
