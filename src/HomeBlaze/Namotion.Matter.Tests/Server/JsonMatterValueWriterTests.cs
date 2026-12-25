using System.Buffers;
using System.Text.Json;
using System.Text;
using Namotion.Matter.Server.Protocol;
using Namotion.Matter.Server;
using Namotion.Matter.Values;

namespace Namotion.Matter.Tests.Server;

public class JsonMatterValueWriterTests
{
    private static string Write(IMatterPayload payload, bool keyFieldsByTag = false)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var jsonWriter = new Utf8JsonWriter(buffer))
        {
            JsonMatterValueWriter.WriteValue(jsonWriter, payload, keyFieldsByTag);
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    [Fact]
    public void WhenWritingStruct_ThenFieldsAreKeyedByName()
    {
        // Arrange
        var payload = MatterPayload.Create(writer =>
        {
            writer.WriteStartStruct();
            writer.WriteFieldName(0, "level");
            writer.WriteUInt64(128);
            writer.WriteFieldName(1, "transitionTime");
            writer.WriteNull();
            writer.WriteEndStruct();
        });

        // Act
        var json = Write(payload);

        // Assert
        Assert.Equal("{\"level\":128,\"transitionTime\":null}", json);
    }

    [Fact]
    public void WhenWritingStructKeyedByTag_ThenFieldsAreKeyedByTheirTags()
    {
        // Arrange
        var payload = MatterPayload.Create(writer =>
        {
            writer.WriteStartStruct();
            writer.WriteFieldName(1, "privilege");
            writer.WriteUInt64(5);
            writer.WriteFieldName(uint.MaxValue, "subjects");
            writer.WriteStartList();
            writer.WriteStartStruct();
            writer.WriteFieldName(254, "fabricIndex");
            writer.WriteUInt64(1);
            writer.WriteEndStruct();
            writer.WriteEndList();
            writer.WriteEndStruct();
        });

        // Act
        var json = Write(payload, keyFieldsByTag: true);

        // Assert
        Assert.Equal("{\"1\":5,\"4294967295\":[{\"254\":1}]}", json);
    }

    [Fact]
    public void WhenWritingListOfPrimitives_ThenJsonArrayIsWritten()
    {
        // Arrange
        var payload = MatterPayload.Create(writer =>
        {
            writer.WriteStartList();
            writer.WriteBoolean(true);
            writer.WriteInt64(-5);
            writer.WriteDouble(1.5);
            writer.WriteString("a");
            writer.WriteBytes([1, 2, 3]);
            writer.WriteEndList();
        });

        // Act
        var json = Write(payload);

        // Assert
        Assert.Equal("[true,-5,1.5,\"a\",\"AQID\"]", json);
    }

    [Fact]
    public void WhenWritingEmptyPayload_ThenEmptyStructIsWritten()
    {
        // Act
        var json = Write(MatterPayload.Empty);

        // Assert
        Assert.Equal("{}", json);
    }
}
