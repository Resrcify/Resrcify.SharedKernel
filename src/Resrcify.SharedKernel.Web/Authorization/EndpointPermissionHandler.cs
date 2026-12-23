using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace Resrcify.SharedKernel.Web.Authorization;

/// <summary>Meets the requirements of an endpoint that needs a permission, from the caller's claims alone.</summary>
internal sealed class EndpointPermissionHandler(
    IOptions<EndpointPermissionOptions> options)
    : IAuthorizationHandler
{
    private readonly PermissionClaims _claims = new(options.Value);

    public Task HandleAsync(AuthorizationHandlerContext context)
    {
        var met = context.PendingRequirements
            .Where(requirement => IsMet(requirement, context))
            .ToArray();
        foreach (var requirement in met)
            context.Succeed(requirement);

        return Task.CompletedTask;
    }

    private bool IsMet(
        IAuthorizationRequirement requirement,
        AuthorizationHandlerContext context)
        => requirement switch
        {
            SignedInRequirement => context.User.Identities.Any(identity => identity.IsAuthenticated),
            PermissionRequirement permission => _claims.HoldAnyOf(context.User, permission.Permissions),
            _ => false,
        };
}
