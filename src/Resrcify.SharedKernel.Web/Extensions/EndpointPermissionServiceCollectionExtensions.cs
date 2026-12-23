using System;
using System.Linq;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Resrcify.SharedKernel.Web.Authorization;

namespace Resrcify.SharedKernel.Web.Extensions;

/// <summary>
/// Checks each endpoint's permission (<c>RequirePermission(...)</c>) with ASP.NET Core's own authorization, whatever
/// signed the caller in: an access token (<c>AddJwtBearerAuthentication</c>), a cookie, an API key. An endpoint that
/// says nothing about who may call it is refused to everybody; one that is open says <c>AllowAnonymous()</c>. A refusal
/// is the scheme's own 401 or 403 with problem details. While the callers are taught to send a login, the service may
/// only count what it would refuse (<see cref="EndpointPermissionOptions.Mode"/>).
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
    /// It answers refusals in place of ASP.NET Core's <see cref="IAuthorizationMiddlewareResultHandler"/>: a service with
    /// one of its own registers it afterwards, and then nothing is counted or let through.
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
        var section = configuration.GetSection(sectionName);
        services
            .AddOptions<EndpointPermissionOptions>()
            .Validate(_ => NamesAMode(section[nameof(EndpointPermissionOptions.Mode)]), ModeMessage(sectionName));
        return services.AddEndpointPermissions(section.Bind, sectionName);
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
                options => !options.ClaimTypes
                    .Concat(options.SpaceSeparatedClaimTypes)
                    .Concat(options.ClientClaimTypes)
                    .Any(string.IsNullOrWhiteSpace),
                $"{sectionName}: a claim type can't be blank.")
            .Validate(
                options => Enum.IsDefined(options.Mode),
                ModeMessage(sectionName))
            .ValidateOnStart();

        var authorization = services.AddAuthorizationBuilder();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAuthorizationHandler, EndpointPermissionHandler>());
        services.TryAddSingleton<EndpointAuthorizationReport>();
        services.AddTransient<IAuthorizationMiddlewareResultHandler, EndpointAuthorizationResultHandler>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, EndpointPermissionModeNotice>());

        // After every Configure, the service's own included: the policies are made from its default policy.
        services
            .AddOptions<AuthorizationOptions>()
            .PostConfigure(EndpointPermissionPolicies.AddTo);
        return authorization;
    }

    // By its name alone: a number, or both names at once ("Refuse,Count"), would be read as a mode nobody wrote.
    private static bool NamesAMode(string? configured)
        => configured is null
            || Enum.GetNames<EndpointPermissionMode>().Contains(configured, StringComparer.OrdinalIgnoreCase);

    private static string ModeMessage(string sectionName)
        => $"{sectionName}: Mode is {nameof(EndpointPermissionMode.Refuse)} or {nameof(EndpointPermissionMode.Count)}.";
}
