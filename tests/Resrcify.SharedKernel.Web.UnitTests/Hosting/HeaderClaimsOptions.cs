using Microsoft.AspNetCore.Authentication;

namespace Resrcify.SharedKernel.Web.UnitTests.Hosting;

/// <summary>How <see cref="HeaderClaimsAuthentication"/> answers.</summary>
internal sealed class HeaderClaimsOptions
    : AuthenticationSchemeOptions
{
    /// <summary>What it writes to a caller who isn't signed in, if anything.</summary>
    public string? ChallengeBody { get; set; }
}
