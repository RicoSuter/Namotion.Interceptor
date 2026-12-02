using Namotion.Devices.ZWave.Mapping;

namespace Namotion.Devices.ZWave.Tests.Mapping;

public class ZWaveValueConversionTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(99, 1)]
    [InlineData(50, 0.5051)]
    public void WhenALevelIsConvertedToBrightness_ThenItIsTheLevelDividedBy99(byte level, decimal expected)
    {
        // Act
        var brightness = ZWaveValueConversion.LevelToBrightness(level);

        // Assert
        Assert.Equal(expected, brightness);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 99)]
    [InlineData(0.5, 50)]
    [InlineData(0.001, 1)]
    public void WhenABrightnessIsConvertedToALevel_ThenItIsRoundedAndAtLeast1AboveZero(decimal brightness, byte expected)
    {
        // Act
        var level = ZWaveValueConversion.BrightnessToLevel(brightness);

        // Assert
        Assert.Equal(expected, level);
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(1.1)]
    public void WhenABrightnessIsOutsideZeroToOne_ThenItThrows(decimal brightness)
    {
        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => ZWaveValueConversion.BrightnessToLevel(brightness));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(99, 0)]
    [InlineData(33, 0.6667)]
    public void WhenALevelIsConvertedToAPosition_ThenZeroIsClosedAnd99IsOpen(byte level, decimal expected)
    {
        // Act
        var position = ZWaveValueConversion.LevelToPosition(level);

        // Assert
        Assert.Equal(expected, position);
    }

    [Theory]
    [InlineData(0, 99)]
    [InlineData(1, 0)]
    [InlineData(0.5, 50)]
    public void WhenAPositionIsConvertedToALevel_ThenOpenIs99AndClosedIsZero(decimal position, byte expected)
    {
        // Act
        var level = ZWaveValueConversion.PositionToLevel(position);

        // Assert
        Assert.Equal(expected, level);
    }

    [Fact]
    public void WhenAPositionIsOutsideZeroToOne_ThenItThrows()
    {
        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => ZWaveValueConversion.PositionToLevel(1.5m));
    }

    [Theory]
    [InlineData(32, 0)]
    [InlineData(212, 100)]
    [InlineData(70.7, 21.5)]
    public void WhenFahrenheitIsConverted_ThenItIsCelsiusRoundedToTwoDigits(decimal fahrenheit, decimal expected)
    {
        // Act
        var celsius = ZWaveValueConversion.FahrenheitToCelsius(fahrenheit);

        // Assert
        Assert.Equal(expected, celsius);
    }

    [Fact]
    public void WhenUnitsAreConverted_ThenPercentKilowattHoursAndInchesBecomeFractionWattHoursAndMillimeters()
    {
        // Act & Assert
        Assert.Equal(0.87m, ZWaveValueConversion.PercentToFraction(87m));
        Assert.Equal(1234m, ZWaveValueConversion.KilowattHoursToWattHours(1.234m));
        Assert.Equal(25.4m, ZWaveValueConversion.InchesToMillimeters(1m));
    }
}
