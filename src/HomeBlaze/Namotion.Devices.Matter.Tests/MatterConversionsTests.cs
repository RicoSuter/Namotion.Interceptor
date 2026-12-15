using HomeBlaze.Abstractions.Sensors;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter.Tests;

public class MatterConversionsTests
{
    [Theory]
    [InlineData((short)2150, 21.5)]
    [InlineData((short)-1000, -10)]
    public void WhenTemperatureIsConverted_ThenItIsInDegreesCelsius(short measuredValue, double expected)
        => Assert.Equal((decimal)expected, MatterConversions.ToTemperature(measuredValue));

    [Fact]
    public void WhenHumidityIsConverted_ThenItIsAFraction()
        => Assert.Equal(0.4512m, MatterConversions.ToHumidity(4512));

    [Theory]
    [InlineData((ushort)0, 0)]
    [InlineData((ushort)1, 1)]
    [InlineData((ushort)40001, 10000)]
    public void WhenIlluminanceIsConverted_ThenItIsInLux(ushort measuredValue, double expected)
        => Assert.Equal((decimal)expected, MatterConversions.ToIlluminance(measuredValue));

    [Fact]
    public void WhenOccupancyHasBitZero_ThenPresenceIsDetected()
    {
        Assert.True(MatterConversions.ToIsPresent(OccupancySensing.OccupancyBitmap.Occupied));
        Assert.False(MatterConversions.ToIsPresent(0));
    }

    [Fact]
    public void WhenContactStateIsConverted_ThenTrueIsClosed()
    {
        Assert.Equal(DoorState.Closed, MatterConversions.ToDoorState(true));
        Assert.Equal(DoorState.Open, MatterConversions.ToDoorState(false));
    }

    [Theory]
    [InlineData(1.0, null, null, 254)]
    [InlineData(0.5, null, null, 127)]
    [InlineData(0.001, 10, 200, 10)]
    [InlineData(1.0, 10, 200, 200)]
    public void WhenBrightnessIsConverted_ThenLevelIsClampedToTheRange(double brightness, int? minLevel, int? maxLevel, int expected)
        => Assert.Equal((byte)expected, MatterConversions.ToLevel((decimal)brightness, (byte?)minLevel, (byte?)maxLevel));

    [Theory]
    [InlineData((ushort)153, 0.0)]
    [InlineData((ushort)500, 1.0)]
    public void WhenColorTemperatureIsConverted_ThenWarmIsZeroAndCoolIsOne(ushort mireds, double expected)
        => Assert.Equal((decimal)expected, MatterConversions.ToColorTemperature((ushort)(653 - mireds), 153, 500));

    [Fact]
    public void WhenColorTemperatureRangeIsUnknown_ThenColorTemperatureIsNull()
        => Assert.Null(MatterConversions.ToColorTemperature(300, null, 500));

    [Fact]
    public void WhenColorTemperatureIsSet_ThenMiredsAreWithinThePhysicalRange()
    {
        Assert.Equal((ushort)500, MatterConversions.ToMireds(0m, 153, 500));
        Assert.Equal((ushort)153, MatterConversions.ToMireds(1m, 153, 500));
    }

    [Theory]
    [InlineData(0, 1, "#FF0000")]
    [InlineData(120, 1, "#00FF00")]
    [InlineData(240, 0.5, "#8080FF")]
    public void WhenHueAndSaturationAreConverted_ThenColorHasFullValue(double hue, double saturation, string expected)
        => Assert.Equal(expected, MatterConversions.FromHueSaturation(hue, saturation));

    [Fact]
    public void WhenRedIsConvertedToXyAndBack_ThenColorIsRed()
    {
        // Act
        var (x, y) = MatterConversions.ToXy("#FF0000");

        // Assert
        Assert.Equal("#FF0000", MatterConversions.FromXy(x, y));
    }

    [Fact]
    public void WhenWhitePointIsConverted_ThenColorIsWhite()
        => Assert.Equal("#FFFFFF", MatterConversions.FromXy(0.3127, 0.3290));

    [Fact]
    public void WhenColorIsNotHex_ThenFormatExceptionIsThrown()
        => Assert.Throws<FormatException>(() => MatterConversions.ToXy("red"));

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
        // Act & Assert
        Assert.Equal(1.0, MatterConversions.FromSaturation(254));
        Assert.Equal(254, MatterConversions.ToSaturation(1.0));
    }
}
