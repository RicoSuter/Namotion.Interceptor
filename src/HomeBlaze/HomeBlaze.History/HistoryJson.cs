using System.Text.Json;
using System.Text.Json.Serialization;

namespace HomeBlaze.History;

/// <summary>
/// Serializes the value of a historizable type that is not a known scalar into the JSON the stores record.
/// </summary>
internal static class HistoryJson
{
    // These options define the stored shape. Changing them changes the shape of every new row while stored rows
    // keep the previous one.
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>
    /// Serializes <paramref name="value"/> by its runtime type. Throws <see cref="NotSupportedException"/> or
    /// <see cref="JsonException"/> when the type cannot be serialized.
    /// </summary>
    public static JsonElement Serialize(object value) =>
        JsonSerializer.SerializeToElement(value, value.GetType(), SerializerOptions);
}
