using System.Linq;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;

namespace Resrcify.SharedKernel.Web.Authorization;

/// <summary>The authorization policies behind <c>RequirePermission(...)</c>, made from the service's own default policy.</summary>
internal static class EndpointPermissionPolicies
{
    /// <summary>
    /// The policy an endpoint that needs a permission names. Named, so that such an endpoint answers with an error when
    /// <c>AddEndpointPermissions</c> was never called: nothing would read the permission.
    /// </summary>
    public const string SignedIn = "Resrcify.SharedKernel.Web.EndpointPermissions";

    /// <summary>Adds the policies to <paramref name="options"/>; run after the service's own configuration of them.</summary>
    public static void AddTo(AuthorizationOptions options)
        => options.AddPolicy(SignedIn, SignedInAs(options.DefaultPolicy));

    // The default policy with "is signed in" asked by this package's own requirement; what else it asks for stays.
    private static AuthorizationPolicy SignedInAs(AuthorizationPolicy defaultPolicy)
    {
        var others = defaultPolicy.Requirements
            .Where(requirement => requirement is not DenyAnonymousAuthorizationRequirement);
        return new AuthorizationPolicyBuilder()
            .AddAuthenticationSchemes([.. defaultPolicy.AuthenticationSchemes])
            .AddRequirements([new SignedInRequirement(), .. others])
            .Build();
    }
}
