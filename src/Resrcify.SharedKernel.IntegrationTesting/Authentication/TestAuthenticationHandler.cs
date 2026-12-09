using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace Resrcify.SharedKernel.IntegrationTesting.Authentication;

/// <summary>
/// Signs a test's request in from its headers (<see cref="TestAuthentication"/>): <see cref="TestAuthentication.UserHeader"/>
/// names the user; <see cref="TestAuthentication.RoleHeader"/>, <see cref="TestAuthentication.PermissionHeader"/> and
/// <see cref="TestAuthentication.ClaimHeader"/> add to it. A request without the user header is anonymous (no result), so
/// the endpoint's own rules answer it with a 401, and a signed-in user without what a policy needs gets a 403.
/// </summary>
internal sealed class TestAuthenticationHandler(
    IOptionsMonitor<TestAuthenticationOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<TestAuthenticationOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var user = Request.Headers[TestAuthentication.UserHeader].ToString();
        if (string.IsNullOrWhiteSpace(user))
            return Task.FromResult(AuthenticateResult.NoResult());

        List<Claim> claims =
        [
            new(ClaimTypes.NameIdentifier, user),
            new(TestAuthentication.SubjectClaim, user),
            new(ClaimTypes.Name, user),
        ];
        claims.AddRange(ValuesOf(TestAuthentication.RoleHeader).Select(role => new Claim(Options.RoleClaimType, role)));
        claims.AddRange(ValuesOf(TestAuthentication.PermissionHeader).Select(permission => new Claim(Options.PermissionClaimType, permission)));
        foreach (var claim in ValuesOf(TestAuthentication.ClaimHeader))
        {
            var separator = claim.IndexOf('=', StringComparison.Ordinal);
            if (separator <= 0)
                return Task.FromResult(AuthenticateResult.Fail(
                    $"{TestAuthentication.ClaimHeader} takes type=value, not \"{claim}\"."));
            claims.Add(new Claim(claim[..separator], claim[(separator + 1)..]));
        }

        var identity = new ClaimsIdentity(claims, Scheme.Name, ClaimTypes.Name, Options.RoleClaimType);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }

    // Each header line, and each comma-separated value in it.
    private IEnumerable<string> ValuesOf(string header)
        => Request.Headers.TryGetValue(header, out StringValues lines)
            ? lines
                .SelectMany(line => (line ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            : [];
}
