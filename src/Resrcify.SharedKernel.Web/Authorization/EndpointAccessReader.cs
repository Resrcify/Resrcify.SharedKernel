using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Http;
using Resrcify.SharedKernel.Abstractions.Authorization;

namespace Resrcify.SharedKernel.Web.Authorization;

/// <summary>
/// Reads who may call an endpoint from the same metadata, and by the same policies, as ASP.NET Core's authorization
/// middleware does for a request.
/// </summary>
internal static class EndpointAccessReader
{
    public static async Task<EndpointAccess> ReadAsync(
        Endpoint endpoint,
        IAuthorizationPolicyProvider policies)
    {
        var requirements = await RequirementsOfAsync(endpoint, policies);
        var permissions = requirements
            .OfType<PermissionRequirement>()
            .SelectMany(requirement => requirement.Permissions)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return new EndpointAccess(
            EndpointNames.Of(endpoint),
            KindOf(endpoint, requirements, permissions),
            permissions);
    }

    private static EndpointAccessKind KindOf(
        Endpoint endpoint,
        IAuthorizationRequirement[] requirements,
        string[] permissions)
    {
        if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            return EndpointAccessKind.Open;
        if (requirements.Length == 0)
            return EndpointAccessKind.Unstated;
        if (permissions.Length > 0)
            return EndpointAccessKind.Permission;

        return requirements.All(requirement => requirement is DenyAnonymousAuthorizationRequirement)
            ? EndpointAccessKind.SignedIn
            : EndpointAccessKind.Policy;
    }

    // Of what the endpoint itself says: the fallback policy holds for one that says nothing, which is told apart.
    private static async Task<IAuthorizationRequirement[]> RequirementsOfAsync(
        Endpoint endpoint,
        IAuthorizationPolicyProvider policies)
    {
        var authorizeData = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
        var ownPolicies = endpoint.Metadata.GetOrderedMetadata<AuthorizationPolicy>();
        var policy = authorizeData.Count + ownPolicies.Count > 0
            ? await AuthorizationPolicy.CombineAsync(policies, authorizeData, ownPolicies)
            : null;
        var ownRequirements = endpoint.Metadata
            .GetOrderedMetadata<IAuthorizationRequirementData>()
            .SelectMany(data => data.GetRequirements());
        return [.. policy?.Requirements ?? [], .. ownRequirements];
    }
}
