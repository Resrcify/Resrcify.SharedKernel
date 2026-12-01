using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.OpenApi;

namespace Resrcify.SharedKernel.Web.Versioning;

/// <summary>
/// The OpenAPI documents the service has: one per group the API explorer finds, and Asp.Versioning's explorer groups
/// the APIs by version (<c>v1</c>). <c>MapOpenApi</c> serves these names only (any other is a 404), and the build-time
/// document generation asks for them too. The groups are read when a document is asked for, after every API is mapped,
/// so a minimal API mapped after the services were built has its version's document.
/// </summary>
internal sealed class ApiVersionDocumentNames(
    IApiDescriptionGroupCollectionProvider explorer)
    : IAdditionalOpenApiDocumentNameResolver
{
    public IEnumerable<string> ResolveDocumentNames()
        => explorer.ApiDescriptionGroups.Items
            .Select(group => group.GroupName)
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase);
}
