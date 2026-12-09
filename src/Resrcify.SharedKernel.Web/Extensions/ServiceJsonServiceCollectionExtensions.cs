using System;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Resrcify.SharedKernel.Web.Endpoints;

namespace Resrcify.SharedKernel.Web.Extensions;

/// <summary>The JSON a service's minimal-API endpoints read and write.</summary>
public static class ServiceJsonServiceCollectionExtensions
{
    /// <summary>
    /// The minimal-API endpoints' JSON (<see cref="JsonOptions"/>): the service JSON (<see cref="ServiceJson"/>: camelCase
    /// names read in any case, numbers also from strings and the named floating-point values, trailing commas), then
    /// <paramref name="configure"/> for what a service adds on top (a converter, enums by name).
    /// </summary>
    /// <param name="services">The service's container.</param>
    /// <param name="configure">Runs after the service JSON is set, on the same options; nothing when null.</param>
    /// <example>
    /// <code>
    /// services.AddServiceJson();
    /// services.AddServiceJson(json =&gt; json.Converters.Add(new JsonStringEnumConverter()));   // enums by name too
    /// </code>
    /// </example>
    public static IServiceCollection AddServiceJson(
        this IServiceCollection services,
        Action<JsonSerializerOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.Configure<JsonOptions>(options =>
        {
            ServiceJson.Configure(options.SerializerOptions);
            configure?.Invoke(options.SerializerOptions);
        });
    }
}
