using System.Globalization;

namespace Namotion.Devices.Matter.Tests;

public class MatterUnitsTests
{
    [Theory]
    [InlineData((ushort)0, 0)]
    [InlineData((ushort)1, 1)]
    [InlineData((ushort)40001, 10000)]
    [InlineData((ushort)5000, 3.16)]
    [InlineData((ushort)3011, 2)]
    public void WhenIlluminanceIsConverted_ThenItIsInLuxRoundedToHundredthsWithoutTrailingZeros(ushort value, double expected)
    {
        // Act
        var illuminance = MatterUnits.FromLogLux(value);

        // Assert
        Assert.Equal(((decimal)expected).ToString(CultureInfo.InvariantCulture), illuminance.ToString(CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData(21.5, 100, 2150)]
    [InlineData(-1.5, 10, -15)]
    [InlineData(-327.68, 100, -32768)]
    public void WhenValueIsOnTheWireStep_ThenItConvertsToTheWireValue(double value, double divisor, long expected)
    {
        // Act
        var wire = MatterUnits.ToWire((decimal)value, (decimal)divisor, short.MinValue, short.MaxValue, "value");

        // Assert
        Assert.Equal(expected, wire);
    }

    [Fact]
    public void WhenValueIsNull_ThenTheWireValueIsNull()
    {
        // Act
        var wire = MatterUnits.ToWire(null, 100m, short.MinValue, short.MaxValue, "value");

        // Assert
        Assert.Null(wire);
    }
}
