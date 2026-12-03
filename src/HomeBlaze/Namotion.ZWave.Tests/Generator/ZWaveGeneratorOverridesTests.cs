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
              "valueReportKeys": [ { "commandClass": "C", "command": "D", "keys": [ "E" ] } ] }
            """);

        // Assert
        Assert.Equal(["A"], overrides.ExcludedCommandClasses);
        Assert.Empty(overrides.OpaqueCommands);
        Assert.Equal(["B"], overrides.ValueReportExcludedCommandClasses);
        Assert.Equal(["E"], overrides.ValueReportKeys.Single().Keys);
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
    [InlineData("""{ "excludedCommandClasses": null, "opaqueCommands": [], "conditionalParameters": [], "valueReportExcludedCommandClasses": [], "valueReportKeys": [] }""")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": null, "conditionalParameters": [], "valueReportExcludedCommandClasses": [], "valueReportKeys": [] }""")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": [], "conditionalParameters": null, "valueReportExcludedCommandClasses": [], "valueReportKeys": [] }""")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": [], "valueReportExcludedCommandClasses": [], "valueReportKeys": [] }""")]
    [InlineData("""{ "excludedCommandClasses": [ null ], "opaqueCommands": [], "conditionalParameters": [], "valueReportExcludedCommandClasses": [], "valueReportKeys": [] }""")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": [ null ], "conditionalParameters": [], "valueReportExcludedCommandClasses": [], "valueReportKeys": [] }""")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": [ { "commandClass": "A", "command": "B", "reason": null } ], "conditionalParameters": [], "valueReportExcludedCommandClasses": [], "valueReportKeys": [] }""")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": [], "conditionalParameters": [], "valueReportKeys": [] }""")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": [], "conditionalParameters": [], "valueReportExcludedCommandClasses": [] }""")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": [], "conditionalParameters": [], "valueReportExcludedCommandClasses": [ null ], "valueReportKeys": [] }""")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": [], "conditionalParameters": [], "valueReportExcludedCommandClasses": [], "valueReportKeys": [ { "commandClass": "A", "command": "B", "keys": [ null ] } ] }""")]
    [InlineData("""{ "excludedCommandClasses": [], "opaqueCommands": [], "conditionalParameters": [], "valueReportExcludedCommandClasses": [], "valueReportKeys": [ { "commandClass": "A", "command": "B", "keys": [] } ] }""")]
    public void WhenTheJsonHasAMissingOrNullListOrEntryOrEmptyKeys_ThenParsingFails(string json)
    {
        // Act & Assert
        Assert.Throws<InvalidDataException>(() => ZWaveGeneratorOverrides.Parse(json));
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
