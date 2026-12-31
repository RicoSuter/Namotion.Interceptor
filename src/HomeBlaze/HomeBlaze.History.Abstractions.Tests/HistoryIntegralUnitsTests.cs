using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.History.Abstractions.Tests;

public class HistoryIntegralUnitsTests
{
    [Theory]
    [InlineData(StateUnit.Watt, StateUnit.WattHour)]
    [InlineData(StateUnit.Kilowatt, StateUnit.KilowattHour)]
    [InlineData(StateUnit.VoltAmpere, StateUnit.VoltAmpereHour)]
    [InlineData(StateUnit.VoltAmpereReactive, StateUnit.VoltAmpereReactiveHour)]
    [InlineData(StateUnit.Ampere, StateUnit.AmpereHour)]
    [InlineData(StateUnit.MillimeterPerHour, StateUnit.Millimeter)]
    [InlineData(StateUnit.KilometerPerHour, StateUnit.Kilometer)]
    public void WhenAUnitIsPerHour_ThenItsIntegralIsTheUnitTimesHours(StateUnit unit, StateUnit expected)
    {
        // Act
        var hasIntegral = HistoryIntegralUnits.TryGetIntegralUnit(unit, out var integralUnit);

        // Assert
        Assert.True(hasIntegral);
        Assert.Equal(expected, integralUnit);
    }

    [Theory]
    [InlineData(StateUnit.Default)]
    [InlineData(StateUnit.DegreeCelsius)]
    [InlineData(StateUnit.MeterPerSecond)]
    [InlineData(StateUnit.Milliampere)]
    [InlineData(StateUnit.WattHour)]
    public void WhenAUnitHasNoHourBasedIntegral_ThenThereIsNone(StateUnit unit)
    {
        // Act
        var hasIntegral = HistoryIntegralUnits.TryGetIntegralUnit(unit, out var integralUnit);

        // Assert
        Assert.False(hasIntegral);
        Assert.Equal(StateUnit.Default, integralUnit);
    }
}
