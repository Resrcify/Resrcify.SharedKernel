using System;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Resrcify.SharedKernel.Web.Authentication;

namespace Resrcify.SharedKernel.Web.Extensions;

/// <summary>Signs callers in by the JWT access tokens of an OpenID Connect sign-in service.</summary>
public static class JwtBearerAuthenticationServiceCollectionExtensions
{
    // Callers wait for the keys the first time: a sign-in service that hangs must not hold them for the default minute.
    private static readonly TimeSpan KeysTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Authenticates requests by the sign-in service's access tokens, as the default scheme (JWT bearer): the
    /// <see cref="JwtAuthenticationOptions.SectionName"/> section (<c>Authority</c>, <c>Issuer</c>, <c>Audience</c>) is
    /// bound and validated at start-up, the signing keys come from the authority's discovery document, and the issuer,
    /// audience, lifetime and signature are checked, the signature by an asymmetric algorithm only.
    /// <paramref name="configure"/> runs after, for anything else (events, claim mapping). Authorization policies stay the
    /// service's own; which permission an endpoint needs is said with <c>AddEndpointPermissions</c>.
    /// </summary>
    /// <param name="services">The service's container.</param>
    /// <param name="configuration">The configuration holding the section.</param>
    /// <param name="configure">Changes the scheme's own options, after this method's.</param>
    /// <remarks>
    /// Until the signing keys were fetched once, no token can be checked: a call that needs a login and brings one is
    /// answered 503 with <c>Retry-After</c> (<see cref="JwtAuthenticationOptions.KeysRetryInterval"/>), never 401. Fetched
    /// keys are used on while the sign-in service is down. Events the service sets run as ever; with
    /// <c>JwtBearerOptions.EventsType</c>, which replaces them all, the answer is a 401 as without this package.
    /// <c>Microsoft.AspNetCore.Authentication.JwtBearer</c> comes with this package.
    /// </remarks>
    public static AuthenticationBuilder AddJwtBearerAuthentication(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<JwtBearerOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services
            .AddOptions<JwtAuthenticationOptions>()
            .Bind(configuration.GetSection(JwtAuthenticationOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(
                jwt => jwt.HasValidAuthority,
                $"{JwtAuthenticationOptions.SectionName}:{nameof(JwtAuthenticationOptions.Authority)} must be an absolute http(s) URI.")
            .Validate(
                jwt => jwt.HasAllowedScheme,
                $"{JwtAuthenticationOptions.SectionName}:{nameof(JwtAuthenticationOptions.Authority)} must be an https URI, unless " +
                $"{JwtAuthenticationOptions.SectionName}:{nameof(JwtAuthenticationOptions.RequireHttpsMetadata)} is false.")
            .Validate(
                jwt => jwt.HasAllowedAlgorithms,
                $"{JwtAuthenticationOptions.SectionName}:{nameof(JwtAuthenticationOptions.Algorithms)} may name only " +
                $"{string.Join(", ", JwtAuthenticationOptions.AsymmetricAlgorithms)}.")
            .Validate(
                jwt => jwt.KeysRetryInterval > TimeSpan.Zero,
                $"{JwtAuthenticationOptions.SectionName}:{nameof(JwtAuthenticationOptions.KeysRetryInterval)} must be positive.")
            .ValidateOnStart();

        // A delegate, not a type implementing IConfigureNamedOptions<JwtBearerOptions>: MVC loads every type of this
        // assembly to find controllers (ApiController), and such a type would need the JwtBearer package in every
        // controller host, also those that never call this method.
        services
            .AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtAuthenticationOptions>>(Apply)
            .PostConfigure<IOptions<JwtAuthenticationOptions>, ILogger<SigningKeys>>(static (options, jwt, logger) =>
                JwtBearerAnswers.AddTo(options, jwt.Value.KeysRetryInterval, logger));

        return services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(configure ?? (_ => { }));
    }

    /// <summary>
    /// Points the JWT bearer scheme at the sign-in service (<see cref="JwtAuthenticationOptions"/>): signing keys from
    /// the authority's discovery document (JWKS), and the issuer, audience, lifetime, signature and its algorithm all checked.
    /// </summary>
    private static void Apply(
        JwtBearerOptions options,
        IOptions<JwtAuthenticationOptions> jwtOptions)
    {
        var jwt = jwtOptions.Value;

        options.Authority = jwt.Authority;
        options.RequireHttpsMetadata = jwt.RequireHttpsMetadata is not false;
        options.BackchannelTimeout = KeysTimeout;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Audience,
            ValidAlgorithms = jwt.Algorithms.Count > 0 ? jwt.Algorithms : JwtAuthenticationOptions.AsymmetricAlgorithms,
        };
    }
}
