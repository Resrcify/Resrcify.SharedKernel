using System;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Resrcify.SharedKernel.Web.Authentication;

namespace Resrcify.SharedKernel.Web.Extensions;

/// <summary>
/// Calls to another service's protected API as this service's own account in Resrcify.Identity: a token from Identity's
/// JSON <c>client_credentials</c> grant, kept until shortly before it expires, asked for once however many calls need
/// it at the same moment, and forgotten when the service called refuses it.
/// </summary>
/// <example>
/// <code>
/// services.AddServiceAccountTokens(configuration)             // the ServiceAccount section
///     .AddResultResilience(ConfigureResilience);              // the token request's own client
/// services.AddHttpClient(SandboxService.PreviewsClient, ConfigureSandboxClient)
///     .AddResultResilience(ConfigurePreviewsResilience)
///     .AddServiceAccountToken();                              // inside the resilience pipeline: each attempt signed in
/// </code>
/// </example>
public static class ServiceAccountServiceCollectionExtensions
{
    /// <summary>
    /// Registers the service account's tokens from the <paramref name="sectionName"/> section (<c>TokenUrl</c>,
    /// <c>ClientId</c>, <c>ClientSecret</c>, optionally <c>RenewBeforeExpiry</c>), validated when the host starts.
    /// </summary>
    /// <param name="services">The service's container.</param>
    /// <param name="configuration">The configuration holding the section.</param>
    /// <param name="sectionName">The section; <see cref="ServiceAccountOptions.SectionName"/> unless given.</param>
    /// <returns>The client the token is asked for on (<see cref="ServiceAccountOptions.TokenClientName"/>), for its resilience.</returns>
    public static IHttpClientBuilder AddServiceAccountTokens(
        this IServiceCollection services,
        IConfiguration configuration,
        string sectionName = ServiceAccountOptions.SectionName)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionName);
        return services.AddServiceAccountTokens(options => configuration.GetSection(sectionName).Bind(options), sectionName);
    }

    /// <summary>Registers the service account's tokens from <paramref name="configure"/>, validated when the host starts.</summary>
    /// <param name="services">The service's container.</param>
    /// <param name="configure">Sets the token endpoint, the client id and the secret.</param>
    /// <returns>The client the token is asked for on (<see cref="ServiceAccountOptions.TokenClientName"/>), for its resilience.</returns>
    public static IHttpClientBuilder AddServiceAccountTokens(
        this IServiceCollection services,
        Action<ServiceAccountOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);
        return services.AddServiceAccountTokens(configure, ServiceAccountOptions.SectionName);
    }

    /// <summary>
    /// Signs every call of this client in as the service account (a bearer token), registered with
    /// <c>AddServiceAccountTokens</c>. Add it after the client's resilience, so each attempt carries a token fetched
    /// within it. When Identity gives no token, the call is answered with a 503 carrying
    /// <c>ServiceAccount.SignInFailed</c> instead of being sent.
    /// </summary>
    /// <param name="client">The client calling the protected API.</param>
    public static IHttpClientBuilder AddServiceAccountToken(this IHttpClientBuilder client)
    {
        ArgumentNullException.ThrowIfNull(client);
        client.Services.TryAddTransient<ServiceAccountTokenHandler>();
        return client.AddHttpMessageHandler<ServiceAccountTokenHandler>();
    }

    private static IHttpClientBuilder AddServiceAccountTokens(
        this IServiceCollection services,
        Action<ServiceAccountOptions> configure,
        string sectionName)
    {
        services
            .AddOptions<ServiceAccountOptions>()
            .Configure(configure)
            .ValidateDataAnnotations()
            .Validate(
                account => account.HasValidTokenUrl,
                $"{sectionName}:{nameof(ServiceAccountOptions.TokenUrl)} must be an absolute http(s) URI.")
            .Validate(
                account => account.RenewBeforeExpiry >= TimeSpan.Zero,
                $"{sectionName}:{nameof(ServiceAccountOptions.RenewBeforeExpiry)} can't be negative.")
            .ValidateOnStart();

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ServiceAccountTokens>();
        services.TryAddTransient<ServiceAccountTokenHandler>();
        return services.AddHttpClient(
            ServiceAccountOptions.TokenClientName,
            client => client.DefaultRequestHeaders.Accept.Add(new("application/json")));
    }
}
