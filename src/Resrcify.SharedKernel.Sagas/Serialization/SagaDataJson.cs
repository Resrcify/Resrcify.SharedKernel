using System.Text.Json;
using System.Text.Json.Serialization;

namespace Resrcify.SharedKernel.Sagas.Serialization;

/// <summary>A saga's data as JSON, for the administration's view of it: its public properties, enums by name.</summary>
internal static class SagaDataJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Write(object data)
        => JsonSerializer.Serialize(data, data.GetType(), Options);

    public static JsonElement ToElement(object data)
        => JsonSerializer.SerializeToElement(data, data.GetType(), Options);
}
