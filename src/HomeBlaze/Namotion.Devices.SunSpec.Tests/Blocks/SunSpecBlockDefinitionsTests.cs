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
        var definition = Parse("""{ "name": "x", "addresses": [ 100 ], "group": { "name": "x", "points": [ { "name": "A", "type": "uint16", "size": 1 } ] } }""");

        // Assert
        Assert.Equal(ModbusWordOrder.HighWordFirst, definition.WordOrder);
        Assert.Null(definition.Match);
    }

    private const string Point = """{ "name": "A", "type": "uint16", "size": 1 }""";

    private static string Block(string members, string points = Point)
        => $$"""{ "name": "x", {{members}} "group": { "name": "x", "points": [ {{points}} ] } }""";

    public static TheoryData<string, string> InvalidDefinitions => new()
    {
        { """{ "group": { "name": "x", "points": [ { "name": "A", "type": "uint16", "size": 1 } ] } }""", "name" },
        { Block("\"name\": \"Bad Name\",").Replace("\"name\": \"x\", \"name\"", "\"name\""), "must use lowercase" },
        { """{ "name": "x\n", "addresses": [ 1 ], "group": { "name": "x", "points": [ { "name": "A", "type": "uint16", "size": 1 } ] } }""", "must use lowercase" },
        { Block("\"addresses\": [ 1 ], \"id\": 64000,"), "must not have an id" },
        { Block("\"addresses\": [ 1 ], \"wordOrder\": \"Sideways\","), "" },
        { Block("\"addresses\": [ 1 ], \"wordOrder\": 7,"), "word order 7" },
        { """{ "name": "x", "addresses": [ 1 ], "group": { "name": "x", "points": [ { "name": "A", "type": "uint16", "size": 1 } ], "groups": [ { "name": "g", "points": [] } ] } }""", "nested groups" },
        { Block("\"addresses\": [ 1 ],", Point + "," + Point), "defined twice" },
        { Block("\"addresses\": [ 1 ],", """{ "name": "State", "type": "uint16", "size": 1 }"""), "is reserved" },
        { Block("\"addresses\": [ 1 ],", """{ "name": "Title", "type": "uint16", "size": 1 }"""), "is reserved" },
        { Block("\"addresses\": [ 1 ], \"pointOptions\": { \"Missing\": { \"minimum\": 0 } },"), "unknown point Missing" },
        { Block("\"addresses\": [ 1 ], \"pointOptions\": { \"S\": { \"minimum\": 0 } },", """{ "name": "S", "type": "string", "size": 4 }"""), "cannot have a range" },
        { Block("\"addresses\": [ 1 ], \"pointOptions\": { \"F\": { \"cumulative\": true } },", """{ "name": "F", "type": "float32", "size": 2 }"""), "cannot be cumulative" },
        { Block("\"addresses\": [ 1 ], \"pointOptions\": { \"E\": { \"cumulative\": true } },", """{ "name": "E", "type": "enum16", "size": 1, "symbols": [ { "name": "OFF", "value": 0 } ] }"""), "cannot be cumulative" },
        { Block("\"addresses\": [ 1 ], \"pointOptions\": { \"S\": { \"cumulative\": true } },", """{ "name": "S", "type": "sunssf", "size": 1 }"""), "cannot be cumulative" },
        { Block("\"addresses\": [ 1 ],", "null"), "null point" },
        { Block("\"addresses\": [ 1 ],", """{ "name": "P", "type": "pad", "size": 4 }"""), "no readable point" },
        { Block("\"addresses\": [ 1 ], \"pointOptions\": { \"A\": null },"), "null point" },
        { Block("\"addresses\": [ 1 ],", """{ "name": "A", "type": "int16", "size": 1, "sf": "Missing" }"""), "point A of block x names the scale factor Missing" },
        { Block("\"addresses\": [ 1 ],", """{ "name": "A", "type": "int16", "size": 1, "sf": "P" }, { "name": "P", "type": "pad", "size": 1 }"""), "scale factor P" },
        { Block("\"addresses\": [ 1 ],", """{ "name": "A", "type": "int16", "size": 1, "sf": "B" }, { "name": "B", "type": "int16", "size": 1 }"""), "scale factor B" },
        { Block("\"addresses\": [ 1 ], \"pointOptions\": { \"A\": { \"minimum\": 0 } },", """{ "name": "A", "type": "int16", "size": 1, "sf": "S" }, { "name": "S", "type": "sunssf", "size": 1 }"""), "has a scale factor and cannot have a range" },
        { Block("\"addresses\": [ 1 ], \"pointOptions\": { \"A\": { \"minimum\": 5, \"maximum\": 1 } },"), "minimum greater than its maximum" },
        { Block("\"addresses\": [ 1 ],", """{ "name": "A", "type": "nonsense", "size": 1 }"""), "" },
        { Block("\"addresses\": [ 1 ],", """{ "name": "A", "type": "uint16", "size": 0 }"""), "size of at least 1" },
        { Block("\"addresses\": [ 1 ],", """{ "name": "A", "type": "pad", "size": -3 }"""), "size of at least 1" },
        { Block("\"addresses\": [ 1 ],", """{ "name": "A", "type": "pad", "size": 2147483647 }, { "name": "B", "type": "pad", "size": 2147483647 }"""), "is longer than" },
        { Block("\"addresses\": [ -1 ],"), "address -1" },
        { Block("\"addresses\": [ 65536 ],"), "address 65536" },
        { Block("\"addresses\": [ 65535, 65535 ],"), "listed twice" },
        { Block("\"addresses\": [ 100, 100 ],"), "listed twice" },
        { Block("\"addresses\": [ 65535 ],", """{ "name": "A", "type": "uint32", "size": 2 }"""), "address 65535" },
    };

    [Theory]
    [MemberData(nameof(InvalidDefinitions))]
    public void WhenDefinitionIsInvalid_ThenParsingFails(string json, string messageFragment)
    {
        // Act
        var exception = Record.Exception(() => Parse(json));

        // Assert
        Assert.True(exception is JsonException or InvalidDataException, exception?.GetType().Name ?? "no exception");
        Assert.Contains(messageFragment, exception!.Message);
    }

    [Theory]
    [InlineData("\"adresses\": [ 1 ],", "adresses")]
    [InlineData("\"match\": { \"manufacturer\": \"SolarEdge\", \"models\": \"Nexis\" },", "models")]
    [InlineData("\"pointOptions\": { \"A\": { \"minimum\": 0, \"maximun\": 10 } },", "maximun")]
    public void WhenDefinitionHasAnUnknownMember_ThenParsingFails(string members, string unknownMember)
    {
        // Act
        var exception = Record.Exception(() => Parse(Block(members)));

        // Assert
        Assert.IsType<JsonException>(exception);
        Assert.Contains($"'{unknownMember}'", exception.Message);
    }

    [Fact]
    public void WhenBuiltInDefinitionsAreParsed_ThenEveryMemberIsKnown()
    {
        // Act
        var definitions = SunSpecBlockDefinitions.GetBuiltIn();

        // Assert
        Assert.Contains("solaredge_battery", definitions.Keys);
    }

    [Theory]
    [InlineData("Missing")]
    [InlineData("")]
    public void WhenGuardNamesAnUnknownPoint_ThenParseThrows(string guard)
    {
        // Act
        var exception = Record.Exception(() => Parse(Block($"\"guard\": \"{guard}\",", """{ "name": "A", "type": "uint16", "size": 1 }""")));

        // Assert
        var jsonException = Assert.IsType<JsonException>(exception);
        Assert.Equal($"The guard {guard} of block x is not a readable point of the block.", jsonException.Message);
    }

    [Fact]
    public void WhenGuardNamesAPad_ThenParseThrows()
    {
        // Act
        var exception = Record.Exception(() => Parse(Block("\"guard\": \"Gap\",", """{ "name": "A", "type": "uint16", "size": 1 }, { "name": "Gap", "type": "pad", "size": 1 }""")));

        // Assert
        var jsonException = Assert.IsType<JsonException>(exception);
        Assert.Equal("The guard Gap of block x is not a readable point of the block.", jsonException.Message);
    }

    [Fact]
    public void WhenGuardNamesAPoint_ThenItIsParsed()
    {
        // Act
        var definition = Parse(Block("\"guard\": \"A\",", """{ "name": "A", "type": "uint16", "size": 1 }"""));

        // Assert
        Assert.Equal("A", definition.Guard);
    }

    [Fact]
    public void WhenBuiltInSolarEdgeBatteryIsLoaded_ThenItsGuardIsRatedEnergy()
    {
        // Act
        var definition = SunSpecBlockDefinitions.GetBuiltIn()["solaredge_battery"];

        // Assert
        Assert.Equal("RatedEnergy", definition.Guard);
    }

    [Fact]
    public void WhenAddressesAreMissing_ThenParsingSucceedsWithoutSuggestedAddresses()
    {
        // Act
        var definition = Parse(Block(""));

        // Assert
        Assert.Empty(definition.Addresses);
    }

    [Fact]
    public void WhenAddressEndsAtRegisterLimit_ThenParsingSucceeds()
    {
        // Act
        var definition = Parse(Block("\"addresses\": [ 65535 ],"));

        // Assert
        Assert.Equal([65535], definition.Addresses);
    }

    [Theory]
    [InlineData("SolarEdge", null, true)]
    [InlineData("solaredge", "anything", true)]
    [InlineData("SolarEdge", "Nexis", true)]
    [InlineData("Fronius", "Nexis", false)]
    [InlineData(null, "Nexis", false)]
    public void WhenMatchHasManufacturerOnly_ThenOnlyManufacturerIsCompared(string? manufacturer, string? model, bool expected)
    {
        // Arrange
        var match = new SunSpecBlockMatch { Manufacturer = "SolarEdge" };

        // Act
        var result = match.IsMatch(manufacturer, model);

        // Assert
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("SolarEdge", "SE-Nexis 10", true)]
    [InlineData(" solaredge ", " se-nexis", true)]
    [InlineData("SolarEdge", "Other", false)]
    [InlineData("Fronius", "SE-Nexis 10", false)]
    [InlineData("SolarEdge", null, false)]
    public void WhenMatchHasModelPrefix_ThenModelPrefixIsCompared(string manufacturer, string? model, bool expected)
    {
        // Arrange
        var match = new SunSpecBlockMatch { Manufacturer = "SolarEdge", Model = "SE-Nexis" };

        // Act
        var result = match.IsMatch(manufacturer, model);

        // Assert
        Assert.Equal(expected, result);
    }
}
