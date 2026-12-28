using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Namotion.Devices.UniFi.Client.Internal;

/// <summary>
/// Reads a number written as a JSON number or as text, and reads any other value as null instead of failing.
/// </summary>
internal sealed class LenientDecimalConverter : JsonConverter<decimal?>
{
    public override decimal? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Number:
                return reader.TryGetDecimal(out var number) ? number : null;
            case JsonTokenType.String:
                return decimal.TryParse(reader.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
            default:
                // Skip() throws on a reader over a partial buffer, which DeserializeAsync passes for a stream; parsing
                // reads the value, which the serializer has buffered completely before calling a converter.
                using (JsonDocument.ParseValue(ref reader))
                {
                    return null;
                }
        }
    }

    public override void Write(Utf8JsonWriter writer, decimal? value, JsonSerializerOptions options) =>
        throw new NotSupportedException("The internal API models are only read.");
}
