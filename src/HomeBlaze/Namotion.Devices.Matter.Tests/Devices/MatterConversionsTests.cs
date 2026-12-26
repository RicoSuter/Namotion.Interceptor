using HomeBlaze.Abstractions.Sensors;
using Namotion.Devices.Matter.Devices;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter.Tests.Devices;

public class MatterConversionsTests
{
    [Theory]
    [InlineData((short)-1000, -10)]
    public void WhenTemperatureIsConverted_ThenItIsInDegreesCelsius(short measuredValue, double expected)
    {
        // Act
        var temperature = MatterConversions.ToTemperature(measuredValue);

        // Assert
        Assert.Equal((decimal)expected, temperature);
    }

    [Theory]
    [InlineData((ushort)0, 0)]
    [InlineData((ushort)1, 1)]
    public void WhenIlluminanceIsConverted_ThenItIsInLux(ushort measuredValue, double expected)
    {
        // Act
        var illuminance = MatterConversions.ToIlluminance(measuredValue);

        // Assert
        Assert.Equal((decimal)expected, illuminance);
    }

    [Fact]
    public void WhenOccupancyHasBitZero_ThenPresenceIsDetected()
    {
        // Act
        var occupied = MatterConversions.ToIsPresent(OccupancySensing.OccupancyBitmap.Occupied);
        var unoccupied = MatterConversions.ToIsPresent(0);

        // Assert
        Assert.True(occupied);
        Assert.False(unoccupied);
    }

    [Fact]
    public void WhenContactStateIsConverted_ThenTrueIsClosed()
    {
        // Act
        var inContact = MatterConversions.ToDoorState(true);
        var notInContact = MatterConversions.ToDoorState(false);

        // Assert
        Assert.Equal(DoorState.Closed, inContact);
        Assert.Equal(DoorState.Open, notInContact);
    }

    [Theory]
    [InlineData(1.0, null, null, 254)]
    [InlineData(0.001, 10, 200, 10)]
    [InlineData(1.0, 10, 200, 200)]
    [InlineData(0.001, 0, null, 1)]
    [InlineData(0.5, 200, 100, 100)]
    [InlineData(0.5, null, 0, 1)]
    public void WhenBrightnessIsConverted_ThenLevelIsClampedToTheRange(double brightness, int? minLevel, int? maxLevel, int expected)
    {
        // Act
        var level = MatterConversions.ToLevel((decimal)brightness, (byte?)minLevel, (byte?)maxLevel);

        // Assert
        Assert.Equal((byte)expected, level);
    }

    [Theory]
    [InlineData((ushort)153, 0.0)]
    [InlineData((ushort)500, 1.0)]
    public void WhenColorTemperatureIsConverted_ThenWarmIsZeroAndCoolIsOne(ushort mireds, double expected)
    {
        // Act
        var colorTemperature = MatterConversions.ToColorTemperature((ushort)(653 - mireds), 153, 500);

        // Assert
        Assert.Equal((decimal)expected, colorTemperature);
    }

    [Fact]
    public void WhenColorTemperatureRangeIsUnknown_ThenColorTemperatureIsNull()
    {
        // Act
        var colorTemperature = MatterConversions.ToColorTemperature(300, null, 500);

        // Assert
        Assert.Null(colorTemperature);
    }

    [Fact]
    public void WhenColorTemperatureIsSet_ThenMiredsAreWithinThePhysicalRange()
    {
        // Act
        var warmest = MatterConversions.ToMireds(0m, 153, 500);
        var coolest = MatterConversions.ToMireds(1m, 153, 500);

        // Assert
        Assert.Equal((ushort)500, warmest);
        Assert.Equal((ushort)153, coolest);
    }

    [Theory]
    [InlineData(0, 1, "#FF0000")]
    [InlineData(120, 1, "#00FF00")]
    [InlineData(240, 0.5, "#8080FF")]
    public void WhenHueAndSaturationAreConverted_ThenColorHasFullValue(double hue, double saturation, string expected)
    {
        // Act
        var color = MatterConversions.FromHueSaturation(hue, saturation);

        // Assert
        Assert.Equal(expected, color);
    }

    [Fact]
    public void WhenRedIsConvertedToXyAndBack_ThenColorIsRed()
    {
        // Act
        var (x, y) = MatterConversions.ToXy("#FF0000");

        // Assert
        Assert.Equal("#FF0000", MatterConversions.FromXy(x, y));
    }

    [Fact]
    public void WhenColorIsNotHex_ThenFormatExceptionIsThrown()
    {
        // Act & Assert
        Assert.Throws<FormatException>(() => MatterConversions.ToXy("red"));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(127, 180)]
    [InlineData(254, 360)]
    public void WhenHueIsConverted_ThenLevelsMapToDegreesAndBack(byte hue, double degrees)
    {
        // Act
        var fromHue = MatterConversions.FromHue(hue);
        var toHue = MatterConversions.ToHue(degrees);

        // Assert
        Assert.Equal(degrees, fromHue, 0.5);
        Assert.Equal(hue, toHue);
    }

    [Fact]
    public void WhenSaturationIsConverted_ThenFullSaturationIsTheMaximumLevel()
    {
        // Act
        var fromSaturation = MatterConversions.FromSaturation(254);
        var toSaturation = MatterConversions.ToSaturation(1.0);

        // Assert
        Assert.Equal(1.0, fromSaturation);
        Assert.Equal(254, toSaturation);
    }

    [Fact]
    public void WhenHueOrSaturationIsHalfwayBetweenLevels_ThenItIsRoundedAwayFromZero()
    {
        // Act: 270 degrees and 0.75 are both 190.5 levels
        var hue = MatterConversions.ToHue(270);
        var saturation = MatterConversions.ToSaturation(0.75);

        // Assert
        Assert.Equal(191, hue);
        Assert.Equal(191, saturation);
    }
}
