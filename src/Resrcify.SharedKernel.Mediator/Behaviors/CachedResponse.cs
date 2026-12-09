using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Resrcify.SharedKernel.Mediator.Behaviors;

/// <summary>
/// A cached response, in a class so a cache that keeps classes keeps a result (a struct) too, and a miss is
/// <see langword="null"/> rather than a default result. Written as the response itself, so an entry reads the same
/// whether a service wrapped it or not.
/// </summary>
[JsonConverter(typeof(CachedResponseJsonConverterFactory))]
internal sealed class CachedResponse<TResponse>(TResponse response)
{
    public TResponse Response { get; } = response;
}

internal sealed class CachedResponseJsonConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert)
        => typeToConvert.IsGenericType && typeToConvert.GetGenericTypeDefinition() == typeof(CachedResponse<>);

    public override JsonConverter? CreateConverter(Type typeToConvert, JsonSerializerOptions options)
        => (JsonConverter?)Activator.CreateInstance(
            typeof(Converter<>).MakeGenericType(typeToConvert.GenericTypeArguments[0]));

    private sealed class Converter<TResponse> : JsonConverter<CachedResponse<TResponse>>
    {
        public override CachedResponse<TResponse> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => new(JsonSerializer.Deserialize<TResponse>(ref reader, options)!);

        public override void Write(Utf8JsonWriter writer, CachedResponse<TResponse> value, JsonSerializerOptions options)
        {
            ArgumentNullException.ThrowIfNull(value);
            JsonSerializer.Serialize(writer, value.Response, options);
        }
    }
}
