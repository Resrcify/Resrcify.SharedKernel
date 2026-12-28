using System;
using System.Linq;
using System.Net.Http;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Resrcify.SharedKernel.Web.UnitTests.Hosting;

/// <summary>
/// Signs a request in with the claims its header lists (<c>type=value; type=value</c>), as any scheme but JWT bearer
/// would. A header saying <c>broken</c> is a login that doesn't pass.
/// </summary>
internal sealed class HeaderClaimsAuthentication(
    IOptionsMonitor<HeaderClaimsOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<HeaderClaimsOptions>(options, logger, encoder)
{
    public const string SchemeName = "HeaderClaims";

    private const string Header = "X-Claims";

    private const string Broken = "broken";

    public static void AddTo(IServiceCollection services)
        => services
            .AddAuthentication(SchemeName)
            .AddScheme<HeaderClaimsOptions, HeaderClaimsAuthentication>(SchemeName, _ => { });

    /// <summary>A GET of <paramref name="path"/> by a caller with <paramref name="claims"/> (<c>null</c>: nobody).</summary>
    public static HttpRequestMessage Get(
        string path,
        string? claims)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
        if (claims is not null)
            request.Headers.Add(Header, claims);
        return request;
    }

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        await base.HandleChallengeAsync(properties);
        if (Options.ChallengeBody is not null)
            await Response.WriteAsync(Options.ChallengeBody, Context.RequestAborted);
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (Request.Headers[Header] is not [{ } listed])
            return Task.FromResult(AuthenticateResult.NoResult());
        if (listed == Broken)
            return Task.FromResult(AuthenticateResult.Fail("The login is broken."));

        var claims = listed
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(claim => claim.Split('=', 2))
            .Select(parts => new Claim(parts[0], parts[1]));
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
    }
}
