using System;
using System.Net.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Resrcify.SharedKernel.Web.Authentication;

namespace Resrcify.SharedKernel.Web.Extensions;

/// <summary>
/// Calls to another service's protected API as this service's own account at the sign-in service: an access token from
/// the OAuth 2.0 client credentials grant, renewed before it expires while the calls go on, asked for once however many
/// calls need it at the same moment, and renewed when the service called refuses it.
/// </summary>
/// <example>
/// <code>
/// services.AddServiceAccountTokens(configuration)             // the ServiceAccount section
///     .AddResultResilience(ConfigureResilience);              // the token request's own client
/// services.AddHttpClient("catalogue", ConfigureCatalogueClient)
///     .AddResultResilience(ConfigureCatalogueResilience)
///     .AddServiceAccountToken();                              // inside the resilience pipeline: each attempt signed in
/// </code>
/// </example>
public static class ServiceAccountServiceCollectionExtensions
{
    // Calls wait for the first token: a sign-in service that hangs must not hold them for the client's default 100 s.
    // A resilience pipeline with a longer total timeout raises it (AddResultResilience).
    private static readonly TimeSpan TokenTimeout = TimeSpan.FromSeconds(10);

    private const int MaxAnswerBytes = 1024 * 1024;

    /// <summary>
    /// Registers the service account's tokens from the <paramref name="sectionName"/> section (<c>TokenUrl</c>,
    /// <c>ClientId</c>, <c>ClientSecret</c>; the rest of <see cref="ServiceAccountOptions"/> has defaults), validated when
    /// the host starts.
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
    /// within it. When the sign-in service gives no token, the call is answered with a 503 carrying
    /// <c>ServiceAccount.SignInFailed</c> instead of being sent, unless
    /// <see cref="ServiceAccountOptions.SendWithoutToken"/> lets it go without.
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
                account => account.HasAllowedScheme,
                $"{sectionName}:{nameof(ServiceAccountOptions.TokenUrl)} must be an https URI, unless " +
                $"{sectionName}:{nameof(ServiceAccountOptions.RequireHttps)} is false.")
            .Validate(
                account => Enum.IsDefined(account.ClientAuthentication),
                $"{sectionName}:{nameof(ServiceAccountOptions.ClientAuthentication)} is " +
                $"{nameof(ServiceAccountClientAuthentication.Basic)} or {nameof(ServiceAccountClientAuthentication.Body)}.")
            .Validate(
                account => account.HasAllowedParameters,
                $"{sectionName}:{nameof(ServiceAccountOptions.Parameters)} can't name grant_type, scope, client_id, client_secret or nothing.")
            .Validate(
                account => account.RenewAfter is > 0 and <= 1,
                $"{sectionName}:{nameof(ServiceAccountOptions.RenewAfter)} is a part of the token's lifetime: above 0, at most 1.")
            .Validate(
                account => account.RenewBeforeExpiry >= TimeSpan.Zero,
                $"{sectionName}:{nameof(ServiceAccountOptions.RenewBeforeExpiry)} can't be negative.")
            .ValidateOnStart();

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ServiceAccountTokens>();
        services.TryAddTransient<ServiceAccountTokenHandler>();
        return services
            .AddHttpClient(ServiceAccountOptions.TokenClientName, ConfigureTokenClient)
            .UseSocketsHttpHandler(static (handler, _) => handler.AllowAutoRedirect = false);
    }

    // No redirect: the secret goes to the token endpoint the service was given, and nowhere it points to.
    private static void ConfigureTokenClient(HttpClient client)
    {
        client.DefaultRequestHeaders.Accept.Add(new("application/json"));
        client.Timeout = TokenTimeout;
        client.MaxResponseContentBufferSize = MaxAnswerBytes;
    }
}
