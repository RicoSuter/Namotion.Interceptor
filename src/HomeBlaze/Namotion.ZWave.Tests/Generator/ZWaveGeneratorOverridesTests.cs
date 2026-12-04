extern alias ZWaveGenerator;

using ZWaveGenerator::Namotion.ZWave.Generator;

namespace Namotion.ZWave.Tests.Generator;

public class ZWaveGeneratorOverridesTests
{
    [Fact]
    public void WhenLoadingTheEmbeddedOverrides_ThenTheyParse()
    {
        // Act
        var overrides = ZWaveGeneratorOverrides.Load();

        // Assert
        Assert.Contains("ZWAVE_CMD_CLASS", overrides.ExcludedCommandClasses);
    }

    [Fact]
    public void WhenEveryListIsGiven_ThenParsingSucceeds()
    {
        // Act
        var overrides = ZWaveGeneratorOverrides.Parse("""
            { "excludedCommandClasses": [ "A" ], "opaqueCommands": [], "conditionalParameters": [], "valueReportExcludedCommandClasses": [ "B" ],
              "valueReportKeys": [ { "commandClass": "C", "command": "D", "keys": [ "E" ] } ],
              "valueReportExcludedCommands": [ { "commandClass": "J", "command": "K" } ],
              "namedValues": [ { "commandClass": "F", "parameter": "G", "values": [ "H", "I" ] } ] }
            """);

        // Assert
        Assert.Equal(["A"], overrides.ExcludedCommandClasses);
        Assert.Empty(overrides.OpaqueCommands);
        Assert.Equal(["B"], overrides.ValueReportExcludedCommandClasses);
        Assert.Equal(["E"], overrides.ValueReportKeys.Single().Keys);
        Assert.Equal("K", overrides.ValueReportExcludedCommands.Single().Command);
        Assert.Equal(["H", "I"], overrides.NamedValues.Single().Values);
    }

    [Theory]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": [], "conditionalParameters": [], "opaqueCommand": [] }""", "opaqueCommand")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": [ { "commandClass": "A", "command": "B", "reason": "C", "comment": "D" } ], "conditionalParameters": [] }""", "comment")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": [], "conditionalParameters": [ { "commandClass": "A", "command": "B", "parameter": "C", "whenParameter": "D", "mask": "0x80", "mask2": "0x01" } ] }""", "mask2")]
    public void WhenTheJsonHasAnUnknownKey_ThenParsingFails(string json, string key)
    {
        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => ZWaveGeneratorOverrides.Parse(json));
        Assert.Contains(key, exception.Message);
    }

    [Theory]
    [InlineData("""{ "excludedCommandClasses": null, "opaqueCommands": [], "conditionalParameters": [], "valueReportExcludedCommandClasses": [], "valueReportKeys": [], "valueReportExcludedCommands": [], "namedValues": [] }""")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": null, "conditionalParameters": [], "valueReportExcludedCommandClasses": [], "valueReportKeys": [], "valueReportExcludedCommands": [], "namedValues": [] }""")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": [], "conditionalParameters": null, "valueReportExcludedCommandClasses": [], "valueReportKeys": [], "valueReportExcludedCommands": [], "namedValues": [] }""")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": [], "valueReportExcludedCommandClasses": [], "valueReportKeys": [], "valueReportExcludedCommands": [], "namedValues": [] }""")]
    [InlineData("""{ "excludedCommandClasses": [ null ], "opaqueCommands": [], "conditionalParameters": [], "valueReportExcludedCommandClasses": [], "valueReportKeys": [], "valueReportExcludedCommands": [], "namedValues": [] }""")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": [ null ], "conditionalParameters": [], "valueReportExcludedCommandClasses": [], "valueReportKeys": [], "valueReportExcludedCommands": [], "namedValues": [] }""")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": [ { "commandClass": "A", "command": "B", "reason": null } ], "conditionalParameters": [], "valueReportExcludedCommandClasses": [], "valueReportKeys": [], "valueReportExcludedCommands": [], "namedValues": [] }""")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": [], "conditionalParameters": [], "valueReportKeys": [], "valueReportExcludedCommands": [], "namedValues": [] }""")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": [], "conditionalParameters": [], "valueReportExcludedCommandClasses": [], "valueReportExcludedCommands": [], "namedValues": [] }""")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": [], "conditionalParameters": [], "valueReportExcludedCommandClasses": [ null ], "valueReportKeys": [], "valueReportExcludedCommands": [], "namedValues": [] }""")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": [], "conditionalParameters": [], "valueReportExcludedCommandClasses": [], "valueReportKeys": [ { "commandClass": "A", "command": "B", "keys": [ null ] } ], "valueReportExcludedCommands": [], "namedValues": [] }""")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": [], "conditionalParameters": [], "valueReportExcludedCommandClasses": [], "valueReportKeys": [ { "commandClass": "A", "command": "B", "keys": [] } ], "valueReportExcludedCommands": [], "namedValues": [] }""")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": [], "conditionalParameters": [], "valueReportExcludedCommandClasses": [], "valueReportKeys": [], "valueReportExcludedCommands": [] }""")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": [], "conditionalParameters": [], "valueReportExcludedCommandClasses": [], "valueReportKeys": [], "valueReportExcludedCommands": [], "namedValues": null }""")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": [], "conditionalParameters": [], "valueReportExcludedCommandClasses": [], "valueReportKeys": [], "valueReportExcludedCommands": [], "namedValues": [ null ] }""")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": [], "conditionalParameters": [], "valueReportExcludedCommandClasses": [], "valueReportKeys": [], "valueReportExcludedCommands": [], "namedValues": [ { "commandClass": "A", "parameter": "B", "values": [ null ] } ] }""")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": [], "conditionalParameters": [], "valueReportExcludedCommandClasses": [], "valueReportKeys": [], "valueReportExcludedCommands": [], "namedValues": [ { "commandClass": "A", "parameter": "B", "values": [] } ] }""")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": [], "conditionalParameters": [], "valueReportExcludedCommandClasses": [], "valueReportKeys": [], "namedValues": [] }""")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": [], "conditionalParameters": [], "valueReportExcludedCommandClasses": [], "valueReportKeys": [], "valueReportExcludedCommands": [ null ], "namedValues": [] }""")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": [], "conditionalParameters": [], "valueReportExcludedCommandClasses": [], "valueReportKeys": [], "valueReportExcludedCommands": [ { "commandClass": "A", "command": null } ], "namedValues": [] }""")]
    public void WhenTheJsonHasAMissingOrNullListOrEntryOrAnEmptyKeyOrValueList_ThenParsingFails(string json)
    {
        // Act & Assert
        Assert.Throws<InvalidDataException>(() => ZWaveGeneratorOverrides.Parse(json));
    }

    [Fact]
    public void WhenNamedValuesHaveMoreValuesThanAByteHolds_ThenParsingFails()
    {
        // Arrange
        var values = string.Join(", ", Enumerable.Range(0, 257).Select(value => $"\"V{value}\""));
        var json = $$"""
            { "excludedCommandClasses": [], "opaqueCommands": [], "conditionalParameters": [], "valueReportExcludedCommandClasses": [], "valueReportKeys": [],
              "valueReportExcludedCommands": [], "namedValues": [ { "commandClass": "A", "parameter": "B", "values": [ {{values}} ] } ] }
            """;

        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => ZWaveGeneratorOverrides.Parse(json));
        Assert.Contains("A 'B'", exception.Message);
    }

    [Theory]
    [InlineData("0x80", 0x80)]
    [InlineData("0X0f", 0x0F)]
    public void WhenParsingAHexadecimalMask_ThenItIsTheByte(string mask, byte expected)
    {
        // Act
        var value = CreateConditionalParameter(mask).ParseMask();

        // Assert
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData("0x00")]
    [InlineData("0x100")]
    [InlineData("0x")]
    [InlineData("0xZZ")]
    [InlineData("128")]
    [InlineData("0x-1")]
    public void WhenAMaskIsZeroWiderThanAByteOrNoHexadecimalNumber_ThenParsingFails(string mask)
    {
        // Act & Assert
        var exception = Assert.Throws<InvalidDataException>(() => CreateConditionalParameter(mask).ParseMask());
        Assert.Contains($"'{mask}'", exception.Message);
    }

    private static ConditionalParameterOverride CreateConditionalParameter(string mask)
        => new() { CommandClass = "COMMAND_CLASS_TEST", Command = "TEST_REPORT", Parameter = "Value", WhenParameter = "Properties1", Mask = mask };
}
