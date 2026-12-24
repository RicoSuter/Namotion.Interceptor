using HomeBlaze.Energy.Control.Circuits;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Site.Reading;

namespace HomeBlaze.Energy.Tests.Control.Circuits;

public class PossiblePowerTests
{
    private const decimal Maximum = 11040m;

    private readonly PossiblePower _power = new(0m);

    [Fact]
    public void WhenASetpointIsLower_ThenItCountsWhenAReadingHasShownIt()
    {
        // Arrange
        Follow(11000m, null);
        Assert.Equal(Maximum, _power.Value);

        // Act & Assert
        Follow(11000m, LoadSetpoint.OfPower(4140m), isBeforeCommand: true);
        Assert.Equal((Maximum, 0m), (_power.Value, _power.Excess));
        Follow(4200m, LoadSetpoint.OfPower(4140m));
        Assert.Equal((4140m, 0m), (_power.Value, _power.Excess));
        Follow(0m, LoadSetpoint.OfPower(4140m));
        Assert.Equal(4140m, _power.Value);
    }

    [Fact]
    public void WhenTheDeviceDoesNotFollow_ThenTheRestIsExcess()
    {
        // Arrange
        Follow(11000m, null);

        // Act
        Follow(11000m, LoadSetpoint.OfPower(4140m));

        // Assert
        Assert.Equal((11000m, 11000m - 4140m), (_power.Value, _power.Excess));
    }

    [Fact]
    public void WhenASetpointIsHigher_ThenItCountsAtOnce()
    {
        // Arrange
        Follow(0m, LoadSetpoint.Off);
        Assert.Equal(0m, _power.Value);

        // Act
        Follow(0m, LoadSetpoint.OfPower(6900m), isBeforeCommand: true);

        // Assert
        Assert.Equal(6900m, _power.Value);
    }

    [Fact]
    public void WhenNoReadingIsKnown_ThenTheLastPowerStaysPossible()
    {
        // Arrange
        Follow(11000m, null);

        // Act
        Follow(null, LoadSetpoint.Off, isBeforeCommand: true);

        // Assert
        Assert.Equal(Maximum, _power.Value);
        _power.Clear();
        Assert.Equal(0m, _power.Value);
    }

    private void Follow(decimal? lastPower, LoadSetpoint? setpoint, bool isBeforeCommand = false) => _power.Follow(
        new LoadMeasurement(lastPower, null, isBeforeCommand),
        setpoint,
        bookedPower: setpoint?.Power ?? Maximum,
        Maximum);
}
