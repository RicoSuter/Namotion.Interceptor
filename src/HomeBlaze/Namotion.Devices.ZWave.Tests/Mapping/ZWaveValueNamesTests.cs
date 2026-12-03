using Namotion.Devices.ZWave.Mapping;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave.Tests.Mapping;

public class ZWaveValueNamesTests
{
    [Fact]
    public void WhenAKeyHasNoText_ThenTheReportNameHasItsNumber()
    {
        // Act
        var name = ZWaveValueNames.GetReportName("Window Covering", [new ZWaveReportValue("Parameter ID", 13m, null, null, true, null), new ZWaveReportValue("Current Value", 50m, null, null, false, null)]);

        // Assert
        Assert.Equal("Window Covering 13", name);
    }

    [Theory]
    [InlineData(1, null, "Thermostat Mode")]
    [InlineData(2, null, "Thermostat Mode Mode")]
    [InlineData(1, 3, "Thermostat Mode scale 3")]
    public void WhenNamingAValue_ThenItsFieldIsAddedOnlyBesideOtherValuesAndAScaleWithoutUnitAlways(int valueCount, int? scale, string expected)
    {
        // Act
        var name = ZWaveValueNames.GetValueName("Thermostat Mode", new ZWaveReportValue("Mode", 1m, null, null, false, scale), valueCount);

        // Assert
        Assert.Equal(expected, name);
    }

    [Fact]
    public void WhenAValueHasAUnitAndAScale_ThenTheNameHasNoScale()
    {
        // Act
        var name = ZWaveValueNames.GetValueName("Meter", new ZWaveReportValue("Meter Value", 1.5m, null, "kWh", false, 0), 1);

        // Assert
        Assert.Equal("Meter", name);
    }

    [Fact]
    public void WhenAKeyHasText_ThenTheReportNameHasTheTextInsteadOfTheNumber()
    {
        // Act
        var name = ZWaveValueNames.GetReportName("Door Lock Operation", [new ZWaveReportValue("Mode", 1m, "Unsecured", null, true, null)]);

        // Assert
        Assert.Equal("Door Lock Operation Unsecured", name);
    }
}
