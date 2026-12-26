using System.Buffers;
using System.Text;
using System.Text.Json;
using Namotion.Matter.Server.Protocol;
using Namotion.Matter.Values;

namespace Namotion.Matter.Tests;

/// <summary>Reads and writes values in the matterjs-server JSON form.</summary>
internal static class MatterJson
{
    public static MatterValue Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return new MatterValue(document.RootElement.Clone());
    }

    public static string Write(IMatterPayload payload, bool keyFieldsByTag = false)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var jsonWriter = new Utf8JsonWriter(buffer))
        {
            JsonMatterValueWriter.WriteValue(jsonWriter, payload, keyFieldsByTag);
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
