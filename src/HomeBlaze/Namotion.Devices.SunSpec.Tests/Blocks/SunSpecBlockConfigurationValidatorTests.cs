using Namotion.Devices.SunSpec.Blocks;
using Namotion.Devices.SunSpec.Blocks.Definitions;

namespace Namotion.Devices.SunSpec.Tests.Blocks;

public class SunSpecBlockConfigurationValidatorTests
{
    private static readonly IReadOnlyDictionary<string, SunSpecBlockDefinition> Definitions = SunSpecBlockDefinitions.GetBuiltIn();

    private static SunSpecBlockConfiguration Block(string name, int address, int? unitId = null, string definition = "solaredge_battery")
        => new() { Name = name, Definition = definition, Address = address, UnitId = unitId };

    [Fact]
    public void WhenBlocksAreValid_ThenTheDefaultUnitIdIsFilledIn()
    {
        // Act
        var isValid = SunSpecBlockConfigurationValidator.TryValidate(
            [Block("Battery1", 57600), Block("Battery2", 57856)], [1, 2], Definitions, out var blocks, out var error);

        // Assert
        Assert.True(isValid, error);
        Assert.All(blocks, block => Assert.Equal(1, block.UnitId));
    }

    [Fact]
    public void WhenNoBlocksAreConfigured_ThenTheConfigurationIsValid()
    {
        // Act
        var isValid = SunSpecBlockConfigurationValidator.TryValidate(null, [1], Definitions, out var blocks, out _);

        // Assert
        Assert.True(isValid);
        Assert.Empty(blocks);
    }

    [Theory]
    [InlineData("", 57600, null, "solaredge_battery")]
    [InlineData("Battery 1", 57600, null, "solaredge_battery")]
    [InlineData("Battery1", 57600, null, "unknown_block")]
    [InlineData("Battery1", -1, null, "solaredge_battery")]
    [InlineData("Battery1", 65500, null, "solaredge_battery")]
    [InlineData("Battery1", 57600, 9, "solaredge_battery")]
    public void WhenBlockIsInvalid_ThenValidationFails(string name, int address, int? unitId, string definition)
    {
        // Act
        var isValid = SunSpecBlockConfigurationValidator.TryValidate(
            [Block(name, address, unitId, definition)], [1], Definitions, out _, out var error);

        // Assert
        Assert.False(isValid);
        Assert.NotNull(error);
    }

    [Fact]
    public void WhenNamesRepeat_ThenValidationFails()
    {
        // Act
        var isValid = SunSpecBlockConfigurationValidator.TryValidate(
            [Block("Battery", 57600), Block("Battery", 57856)], [1], Definitions, out _, out var error);

        // Assert
        Assert.False(isValid);
        Assert.Contains("Battery", error);
    }

    [Fact]
    public void WhenBlocksOfOneUnitOverlap_ThenValidationFails()
    {
        // Act
        var isValid = SunSpecBlockConfigurationValidator.TryValidate(
            [Block("Battery1", 57600), Block("Battery2", 57650)], [1], Definitions, out _, out var error);

        // Assert
        Assert.False(isValid);
        Assert.Contains("overlap", error);
    }
}
