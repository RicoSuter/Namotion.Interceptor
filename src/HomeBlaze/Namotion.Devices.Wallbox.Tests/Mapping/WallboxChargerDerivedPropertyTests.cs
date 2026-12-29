using Namotion.Devices.Wallbox.Tests.Testing;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests.Mapping;

public class WallboxChargerDerivedPropertyTests
{
    private static WallboxCharger CreateCharger()
    {
        return TestCharger.CreateWithoutCloud();
    }

    // Title

    [Fact]
    public void WhenNameSet_ThenTitleIsName()
    {
        // Arrange
        var charger = CreateCharger();

        // Act
        charger.Name = "Garage Charger";

        // Assert
        Assert.Equal("Garage Charger", charger.Title);
    }

    [Fact]
    public void WhenNameEmpty_ThenTitleIsSerialNumber()
    {
        // Arrange
        var charger = CreateCharger();

        // Act
        charger.SerialNumber = "910037";

        // Assert
        Assert.Equal("910037", charger.Title);
    }

    // Manufacturer is always "Wallbox"

    [Fact]
    public void WhenCreated_ThenManufacturerIsWallbox()
    {
        // Arrange & Act
        var charger = CreateCharger();

        // Assert
        Assert.Equal("Wallbox", charger.Manufacturer);
    }

    // IPowerSensor delegation

    [Fact]
    public void WhenChargingPowerSet_ThenPowerDelegates()
    {
        // Arrange
        var charger = CreateCharger();

        // Act
        charger.ChargingPower = 7360m;

        // Assert
        Assert.Equal(7360m, charger.Power);
    }
}
