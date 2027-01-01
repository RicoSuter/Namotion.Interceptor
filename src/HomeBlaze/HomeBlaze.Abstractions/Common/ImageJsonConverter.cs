using System.Text.Json;
using System.Text.Json.Serialization;

namespace HomeBlaze.Abstractions.Common;

/// <summary>
/// Writes an <see cref="Image"/> as its content type, size in bytes and capture time, without the data.
/// Reading is not supported.
/// </summary>
internal sealed class ImageJsonConverter : JsonConverter<Image>
{
    /// <inheritdoc />
    public override Image Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        throw new NotSupportedException("An image cannot be read from JSON, because its data is not written to JSON.");

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, Image value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("contentType", value.ContentType);
        writer.WriteNumber("size", value.Data.Length);

        if (value.CapturedAt is { } capturedAt)
        {
            writer.WriteString("capturedAt", capturedAt);
        }

        writer.WriteEndObject();
    }
}
