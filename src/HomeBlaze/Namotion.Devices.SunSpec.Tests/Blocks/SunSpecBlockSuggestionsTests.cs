using Namotion.Devices.SunSpec.Blocks;
using Namotion.Devices.SunSpec.Blocks.Definitions;

namespace Namotion.Devices.SunSpec.Tests.Blocks;

public class SunSpecBlockSuggestionsTests
{
    [Fact]
    public void WhenManufacturerMatches_ThenEachUsualAddressIsSuggestedWithANumberedName()
    {
        // Act
        var suggestions = SunSpecBlockSuggestions.Create(1, "SolarEdge", "NX20K", [], SunSpecBlockDefinitions.GetBuiltIn());

        // Assert
        Assert.Equal(
            [new SunSpecBlockSuggestion("Battery1", "solaredge_battery", 57600, 1), new SunSpecBlockSuggestion("Battery2", "solaredge_battery", 57856, 1)],
            suggestions);
    }

    [Fact]
    public void WhenBlockIsAlreadyConfigured_ThenItIsNotSuggestedAndNamesStayUnique()
    {
        // Arrange
        SunSpecBlockConfiguration[] configured = [new() { Name = "Battery2", Definition = "solaredge_battery", Address = 57600, UnitId = 1 }];

        // Act
        var suggestions = SunSpecBlockSuggestions.Create(1, "SolarEdge", null, configured, SunSpecBlockDefinitions.GetBuiltIn());

        // Assert
        var suggestion = Assert.Single(suggestions);
        Assert.Equal(57856, suggestion.Address);
        Assert.NotEqual("Battery2", suggestion.Name);
    }

    [Fact]
    public void WhenAConfiguredBlockSitsWithinTheRegisterGap_ThenTheAddressIsNotSuggested()
    {
        // Arrange
        var definitions = SunSpecBlockDefinitions.GetBuiltIn();
        var length = definitions["solaredge_battery"].Length;
        SunSpecBlockConfiguration[] configured = [new() { Name = "Other", Definition = "solaredge_battery", Address = 57856 + length + 2, UnitId = 1 }];

        // Act
        var suggestions = SunSpecBlockSuggestions.Create(1, "SolarEdge", null, configured, definitions);

        // Assert
        Assert.DoesNotContain(suggestions, suggestion => suggestion.Address == 57856);
    }

    [Fact]
    public void WhenManufacturerDiffers_ThenNothingIsSuggested()
    {
        // Act
        var suggestions = SunSpecBlockSuggestions.Create(1, "Fronius", "Symo", [], SunSpecBlockDefinitions.GetBuiltIn());

        // Assert
        Assert.Empty(suggestions);
    }
}
