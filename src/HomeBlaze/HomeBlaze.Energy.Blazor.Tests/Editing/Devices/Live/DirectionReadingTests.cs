using HomeBlaze.Energy.Blazor.Editing.Devices;
using HomeBlaze.Energy.Blazor.Editing.Devices.Live;
using HomeBlaze.Energy.Blazor.Tests.Testing;

namespace HomeBlaze.Energy.Blazor.Tests.Editing.Devices.Live;

public class DirectionReadingTests
{
    [Theory]
    [InlineData(DeviceValueKind.GridPower, 1200, false, "Now importing 1.2 kW", DirectionState.Clear)]
    [InlineData(DeviceValueKind.GridPower, 1200, true, "Now exporting 1.2 kW", DirectionState.Clear)]
    [InlineData(DeviceValueKind.GridPower, -3400, false, "Now exporting 3.4 kW", DirectionState.Clear)]
    [InlineData(DeviceValueKind.GridPower, 5, false, "Now neither importing nor exporting", DirectionState.Idle)]
    [InlineData(DeviceValueKind.SolarPower, 850, false, "Now producing 850 W", DirectionState.Clear)]
    [InlineData(DeviceValueKind.SolarPower, 850, true, "Now consuming 850 W", DirectionState.Doubtful)]
    [InlineData(DeviceValueKind.SolarPower, 0, true, "Now producing nothing", DirectionState.Idle)]
    [InlineData(DeviceValueKind.BatteryPower, 2000, false, "Now discharging 2 kW", DirectionState.Clear)]
    [InlineData(DeviceValueKind.BatteryPower, -2000, false, "Now charging 2 kW", DirectionState.Clear)]
    [InlineData(DeviceValueKind.BatteryPower, -2000, true, "Now discharging 2 kW", DirectionState.Clear)]
    [InlineData(DeviceValueKind.BatteryPower, -20, false, "Now neither charging nor discharging", DirectionState.Idle)]
    internal void WhenAPowerIsRead_ThenTheTextSaysWhatItMeansWithItsDirection(
        DeviceValueKind kind, int value, bool isInverted, string headline, DirectionState state)
    {
        // Arrange
        using var culture = new CultureScope();

        // Act
        var reading = DirectionReading.Create(kind, value, isInverted);

        // Assert
        Assert.Equal((headline, state), (reading.Now, reading.State));
    }

    [Theory]
    [InlineData(0, 0, 1500, false)] // At night: a solar value with the battery would be 1500.
    [InlineData(0, 1500, 1500, null)]
    [InlineData(-2000, 5000, -2500, null)]
    [InlineData(500, 0, -2000, true)] // The sun fills the battery, so only 0 is left in the solar value, and the house needs 500.
    [InlineData(500, 100, 100, null)]
    public void WhenTheBatteryRuns_ThenTheSolarValueShowsWhetherItContainsIt(int grid, int solar, int battery, bool? expected)
    {
        // Act
        var isIncluded = SolarBatteryCheck.IsBatteryIncluded(grid, solar, battery);

        // Assert
        Assert.Equal(expected, isIncluded);
    }
}
