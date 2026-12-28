using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Resrcify.SharedKernel.Web.Authentication;
using Resrcify.SharedKernel.Web.Extensions;
using Resrcify.SharedKernel.Web.UnitTests.Hosting;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Web.UnitTests.Extensions;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class JwtBearerAuthenticationServiceCollectionExtensionsTests
    : IDisposable
{
    private const string Issuer = "https://login.example.com";
    private const string Audience = "orders";

    private readonly RSA _signingKey = RSA.Create(2048);

    [Fact]
    public void AddJwtBearerAuthentication_ShouldPointTheBearerAtTheAuthority()
    {
        using var provider = Provider();

        var bearer = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme);

        bearer.Authority.ShouldBe("https://login.example.com");
        bearer.RequireHttpsMetadata.ShouldBeTrue();
        bearer.TokenValidationParameters.ValidIssuer.ShouldBe(Issuer);
        bearer.TokenValidationParameters.ValidAudience.ShouldBe(Audience);
        bearer.TokenValidationParameters.ValidateIssuer.ShouldBeTrue();
        bearer.TokenValidationParameters.ValidateAudience.ShouldBeTrue();
        bearer.TokenValidationParameters.ValidateLifetime.ShouldBeTrue();
        bearer.TokenValidationParameters.ValidateIssuerSigningKey.ShouldBeTrue();
    }

    [Fact]
    public void AddJwtBearerAuthentication_ShouldAcceptAsymmetricSignaturesOnly()
        => Bearer(Settings())
            .TokenValidationParameters.ValidAlgorithms
            .ShouldBe(["RS256", "RS384", "RS512", "PS256", "PS384", "PS512", "ES256", "ES384", "ES512"]);

    [Fact]
    public void AddJwtBearerAuthentication_ShouldAcceptOnlyTheAlgorithmsTheSectionNames()
    {
        var settings = Settings();
        settings["Jwt:Algorithms:0"] = "ES256";

        Bearer(settings).TokenValidationParameters.ValidAlgorithms.ShouldBe(["ES256"]);
    }

    [Theory]
    [InlineData("Jwt:Algorithms:0", "none", "Jwt:Algorithms may name only RS256")]
    [InlineData("Jwt:Algorithms:0", "HS256", "Jwt:Algorithms may name only RS256")]
    [InlineData("Jwt:Algorithms:0", "rs256", "Jwt:Algorithms may name only RS256")]
    [InlineData("Jwt:KeysRetryInterval", "00:00:00", "Jwt:KeysRetryInterval must be positive.")]
    public void AddJwtBearerAuthentication_ShouldFailValidation_WhenASettingIsNotAllowed(
        string setting,
        string value,
        string message)
    {
        var settings = Settings();
        settings[setting] = value;
        using var provider = Provider(settings);

        Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IOptions<JwtAuthenticationOptions>>().Value)
            .Message.ShouldContain(message);
    }

    [Fact]
    public async Task AddJwtBearerAuthentication_ShouldMakeTheBearerTheDefaultScheme()
    {
        using var provider = Provider();

        var scheme = await provider.GetRequiredService<IAuthenticationSchemeProvider>().GetDefaultAuthenticateSchemeAsync();

        scheme.ShouldNotBeNull().Name.ShouldBe(JwtBearerDefaults.AuthenticationScheme);
    }

    [Fact]
    public void AddJwtBearerAuthentication_ShouldRefuseAnHttpAuthority_UnlessItIsAllowed()
    {
        using var refusing = Provider(Settings(authority: "http://login.internal", requireHttps: "true"));
        using var allowing = Provider(Settings(authority: "http://login.internal", requireHttps: "false"));

        Should.Throw<OptionsValidationException>(() => refusing.GetRequiredService<IOptions<JwtAuthenticationOptions>>().Value)
            .Message.ShouldContain("Jwt:Authority must be an https URI, unless Jwt:RequireHttpsMetadata is false.");
        allowing.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme)
            .RequireHttpsMetadata
            .ShouldBeFalse();
    }

    [Fact]
    public void AddJwtBearerAuthentication_ShouldRequireHttps_WhenTheSettingIsMissingOrNull()
    {
        var asNull = Settings(authority: "http://login.internal");
        var missing = Settings(authority: "http://login.internal");
        missing.Remove("Jwt:RequireHttpsMetadata");

        foreach (var settings in new[] { asNull, missing })
        {
            using var provider = Provider(settings);
            Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IOptions<JwtAuthenticationOptions>>().Value)
                .Message.ShouldContain("Jwt:Authority must be an https URI");
        }
    }

    [Fact]
    public void AddJwtBearerAuthentication_ShouldLetTheServiceChangeTheBearer_AfterItsOwnSettings()
    {
        using var provider = Provider(configure: bearer => bearer.TokenValidationParameters.ValidAudience = "Other");

        provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme)
            .TokenValidationParameters.ValidAudience
            .ShouldBe("Other");
    }

    [Theory]
    [InlineData(null, Issuer, Audience)]
    [InlineData("login.example.com", Issuer, Audience)]
    [InlineData("https://login.example.com", null, Audience)]
    [InlineData("https://login.example.com", Issuer, null)]
    public void AddJwtBearerAuthentication_ShouldFailValidation_WhenTheSectionIsIncomplete(
        string? authority,
        string? issuer,
        string? audience)
    {
        using var provider = Provider(new Dictionary<string, string?>
        {
            ["Jwt:Authority"] = authority,
            ["Jwt:Issuer"] = issuer,
            ["Jwt:Audience"] = audience,
        });

        Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IOptions<JwtAuthenticationOptions>>().Value);
    }

    [Fact]
    public async Task AddJwtBearerAuthentication_ShouldAcceptTheSignInServicesToken()
    {
        await using var app = await StartAsync();

        using var response = await GetAsync(app, Token(Issuer, Audience, _signingKey));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).ShouldBe("caller-1");
    }

    [Fact]
    public async Task AddJwtBearerAuthentication_ShouldRejectAToken_ForAnotherAudience()
    {
        await using var app = await StartAsync();

        using var response = await GetAsync(app, Token(Issuer, "SomeoneElse", _signingKey));

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task AddJwtBearerAuthentication_ShouldRejectAToken_FromAnotherIssuer()
    {
        await using var app = await StartAsync();

        using var response = await GetAsync(app, Token("Impostor", Audience, _signingKey));

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task AddJwtBearerAuthentication_ShouldRejectAToken_SignedWithAnotherKey()
    {
        await using var app = await StartAsync();
        using var otherKey = RSA.Create(2048);

        using var response = await GetAsync(app, Token(Issuer, Audience, otherKey));

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    public void Dispose()
        => _signingKey.Dispose();

    private static JwtBearerOptions Bearer(Dictionary<string, string?> settings)
    {
        using var provider = Provider(settings);
        return provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(JwtBearerDefaults.AuthenticationScheme);
    }

    private static ServiceProvider Provider(
        Dictionary<string, string?>? settings = null,
        Action<JwtBearerOptions>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddJwtBearerAuthentication(Configuration(settings ?? Settings()), configure);
        return services.BuildServiceProvider();
    }

    private static Dictionary<string, string?> Settings(
        string authority = "https://login.example.com",
        string? requireHttps = null)
        => new()
        {
            ["Jwt:Authority"] = authority,
            ["Jwt:Issuer"] = Issuer,
            ["Jwt:Audience"] = Audience,
            ["Jwt:RequireHttpsMetadata"] = requireHttps,
        };

    private static IConfiguration Configuration(
        Dictionary<string, string?> settings)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();

    // The sign-in service's discovery document, given directly instead of fetched from the authority.
    private Task<WebApplication> StartAsync()
        => TestHosts.StartAsync(
            services =>
            {
                services.AddJwtBearerAuthentication(
                    Configuration(Settings()),
                    bearer =>
                    {
                        var discovery = new OpenIdConnectConfiguration { Issuer = Issuer };
                        discovery.SigningKeys.Add(new RsaSecurityKey(_signingKey.ExportParameters(false)) { KeyId = "key-1" });
                        bearer.Configuration = discovery;
                    });
                services.AddAuthorization();
            },
            app =>
            {
                app.UseAuthentication();
                app.UseAuthorization();
                app.MapGet("/me", (HttpContext context) => context.User.FindFirst("caller")?.Value)
                    .RequireAuthorization();
            });

    private static string Token(
        string issuer,
        string audience,
        RSA key)
        => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            Claims = new Dictionary<string, object> { ["caller"] = "caller-1" },
            SigningCredentials = new SigningCredentials(
                new RsaSecurityKey(key) { KeyId = "key-1" },
                SecurityAlgorithms.RsaSha256),
        });

    private static async Task<HttpResponseMessage> GetAsync(
        WebApplication app,
        string token)
    {
        using var client = app.GetTestClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/me", UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request);
    }
}
