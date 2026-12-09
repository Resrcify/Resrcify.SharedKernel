using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Resrcify.SharedKernel.Web.Endpoints;

/// <summary>
/// The JSON every service's endpoints read and write (<c>services.AddServiceJson()</c>): camelCase names, read in any
/// case; numbers also from strings and the named floating-point values (<c>"NaN"</c>, <c>"Infinity"</c>); trailing
/// commas allowed.
/// </summary>
public static class ServiceJson
{
    /// <summary>
    /// Sets the service JSON on <paramref name="options"/>, keeping its converters (and adding none). Setting it twice
    /// changes nothing the second time.
    /// </summary>
    /// <param name="options">The options to set it on, e.g. a client's or a contract's of the same shape.</param>
    public static void Configure(JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.PropertyNameCaseInsensitive = true;
        options.NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals;
        options.AllowTrailingCommas = true;
    }
}
