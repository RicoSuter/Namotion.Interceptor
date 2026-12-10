using System.Text;
using System.Text.Json;
using Namotion.Devices.SunSpec.Blocks.Definitions;
using Namotion.Interceptor.Modbus;

namespace Namotion.Devices.SunSpec.Tests.Blocks;

public class SunSpecBlockDefinitionsTests
{
    internal const string ValidJson = """
        { "name": "test_battery", "label": "Battery", "wordOrder": "LowWordFirst",
          "match": { "manufacturer": "SolarEdge" }, "addresses": [ 57600, 57856 ],
          "pointOptions": { "Level": { "minimum": 0, "maximum": 100 }, "Charged": { "cumulative": true } },
          "group": { "name": "test_battery", "points": [
            { "name": "Power", "type": "float32", "size": 2, "units": "W" },
            { "name": "Reserved", "type": "pad", "size": 4 },
            { "name": "Level", "type": "float32", "size": 2, "units": "%" },
            { "name": "Charged", "type": "uint64", "size": 4, "units": "Wh" } ] } }
        """;

    internal static SunSpecBlockDefinition Parse(string json)
        => SunSpecBlockDefinitions.Parse(new MemoryStream(Encoding.UTF8.GetBytes(json)));

    [Fact]
    public void WhenDefinitionIsValid_ThenAllExtensionsAreParsed()
    {
        // Act
        var definition = Parse(ValidJson);

        // Assert
        Assert.Equal("test_battery", definition.Name);
        Assert.Equal("Battery", definition.Label);
        Assert.Equal(ModbusWordOrder.LowWordFirst, definition.WordOrder);
        Assert.True(definition.Match!.IsMatch("solaredge", "Nexis"));
        Assert.Equal([57600, 57856], definition.Addresses);
        Assert.Equal(100m, definition.PointOptions["Level"].Maximum);
        Assert.True(definition.PointOptions["Charged"].IsCumulative);
        Assert.Equal(12, definition.Length);
    }

    [Fact]
    public void WhenWordOrderIsMissing_ThenHighWordFirstIsUsed()
    {
        // Act
        var definition = Parse("""{ "name": "x", "group": { "name": "x", "points": [ { "name": "A", "type": "uint16", "size": 1 } ] } }""");

        // Assert
        Assert.Equal(ModbusWordOrder.HighWordFirst, definition.WordOrder);
        Assert.Empty(definition.Addresses);
        Assert.Null(definition.Match);
    }

    [Theory]
    [InlineData("""{ "group": { "name": "x", "points": [ { "name": "A", "type": "uint16", "size": 1 } ] } }""")]
    [InlineData("""{ "name": "Bad Name", "group": { "name": "x", "points": [ { "name": "A", "type": "uint16", "size": 1 } ] } }""")]
    [InlineData("""{ "name": "x", "id": 64000, "group": { "name": "x", "points": [ { "name": "A", "type": "uint16", "size": 1 } ] } }""")]
    [InlineData("""{ "name": "x", "wordOrder": "Sideways", "group": { "name": "x", "points": [ { "name": "A", "type": "uint16", "size": 1 } ] } }""")]
    [InlineData("""{ "name": "x", "group": { "name": "x", "points": [ { "name": "A", "type": "uint16", "size": 1 } ], "groups": [ { "name": "g", "points": [] } ] } }""")]
    [InlineData("""{ "name": "x", "group": { "name": "x", "points": [ { "name": "A", "type": "uint16", "size": 1 }, { "name": "A", "type": "uint16", "size": 1 } ] } }""")]
    [InlineData("""{ "name": "x", "group": { "name": "x", "points": [ { "name": "State", "type": "uint16", "size": 1 } ] } }""")]
    [InlineData("""{ "name": "x", "pointOptions": { "Missing": { "minimum": 0 } }, "group": { "name": "x", "points": [ { "name": "A", "type": "uint16", "size": 1 } ] } }""")]
    [InlineData("""{ "name": "x", "pointOptions": { "S": { "minimum": 0 } }, "group": { "name": "x", "points": [ { "name": "S", "type": "string", "size": 4 } ] } }""")]
    [InlineData("""{ "name": "x", "pointOptions": { "F": { "cumulative": true } }, "group": { "name": "x", "points": [ { "name": "F", "type": "float32", "size": 2 } ] } }""")]
    [InlineData("""{ "name": "x", "group": { "name": "x", "points": [ { "name": "A", "type": "nonsense", "size": 1 } ] } }""")]
    public void WhenDefinitionIsInvalid_ThenParsingFails(string json)
    {
        // Act & Assert
        var exception = Record.Exception(() => Parse(json));
        Assert.True(exception is JsonException or InvalidDataException, exception?.GetType().Name ?? "no exception");
    }
}
