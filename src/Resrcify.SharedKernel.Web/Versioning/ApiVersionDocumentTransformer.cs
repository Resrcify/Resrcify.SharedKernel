using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Resrcify.SharedKernel.Web.Versioning;

/// <summary>
/// What a version's document says about its version, as Asp.Versioning.OpenApi wrote it: the title (the entry
/// assembly's, with the document's name: <c>Orders.Web | v1</c>) and description, the version (<c>1.0</c>, its
/// operations'), the operations of a deprecated version marked deprecated, a parameter's description from its metadata
/// (the <c>api-version</c> query parameter's), and a parameter's default value as its one allowed value (the version).
/// </summary>
internal sealed class ApiVersionDocumentTransformer
    : IOpenApiDocumentTransformer,
    IOpenApiOperationTransformer,
    IOpenApiSchemaTransformer
{
    public Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(context);

        var version = context.DescriptionGroups
            .SelectMany(group => group.Items)
            .Select(description => description.ApiVersion)
            .FirstOrDefault(apiVersion => apiVersion is not null);
        if (version is null)
            return Task.CompletedTask;

        document.Info ??= new OpenApiInfo();
        if (Assembly.GetEntryAssembly() is { } entry)
        {
            var title = entry.GetCustomAttribute<AssemblyTitleAttribute>()?.Title;
            var description = entry.GetCustomAttribute<AssemblyDescriptionAttribute>()?.Description;
            if (!string.IsNullOrEmpty(title))
                document.Info.Title = $"{title} | {context.DocumentName}";
            if (!string.IsNullOrEmpty(description))
                document.Info.Description = description;
        }

        document.Info.Description ??= string.Empty;
        document.Info.Version = version.ToString();
        return Task.CompletedTask;
    }

    public Task TransformAsync(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(context);

        operation.Deprecated |= context.Description.IsDeprecated;
        if (operation.Parameters is not { } parameters)
            return Task.CompletedTask;

        foreach (var description in context.Description.ParameterDescriptions)
        {
            if (description.ModelMetadata?.Description is not { Length: > 0 } text)
                continue;

            foreach (var parameter in parameters.OfType<OpenApiParameter>())
            {
                if (parameter.Name == description.Name && string.IsNullOrEmpty(parameter.Description))
                    parameter.Description = text;
            }
        }

        return Task.CompletedTask;
    }

    public Task TransformAsync(
        OpenApiSchema schema,
        OpenApiSchemaTransformerContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(context);

        if (context.ParameterDescription?.DefaultValue is string value)
        {
            schema.Enum ??= new List<JsonNode>(1);
            schema.Enum.Add(JsonValue.Create(value));
        }

        return Task.CompletedTask;
    }
}
