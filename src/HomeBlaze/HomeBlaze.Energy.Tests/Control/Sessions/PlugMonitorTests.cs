using HomeBlaze.Energy.Control.Sessions;

namespace HomeBlaze.Energy.Tests.Control.Sessions;

public class PlugMonitorTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);

    private readonly PlugMonitor _monitor = new();

    [Fact]
    public void WhenACarComesAndLeaves_ThenItsTimesAreThoseOfTheFirstReadings()
    {
        // Act & Assert
        Assert.False(_monitor.Follow(false, Start));
        Assert.False(_monitor.Follow(true, Start.AddMinutes(1)));
        Assert.False(_monitor.Follow(true, Start.AddMinutes(2)));
        Assert.Equal((Start.AddMinutes(1), null), (_monitor.PluggedInAt, _monitor.UnpluggedAt));

        Assert.False(_monitor.Follow(false, Start.AddMinutes(3)));
        Assert.False(_monitor.Follow(false, Start.AddMinutes(3)));
        Assert.True(_monitor.Follow(false, Start.AddMinutes(4)));
        Assert.False(_monitor.Follow(false, Start.AddMinutes(5)));
        Assert.Equal((null, Start.AddMinutes(3)), (_monitor.PluggedInAt, _monitor.UnpluggedAt));
    }

    [Fact]
    public void WhenOneReadingIsWrongOrUnknown_ThenTheCarIsStillThere()
    {
        // Arrange
        _monitor.Follow(true, Start);

        // Act
        _monitor.Follow(false, Start.AddMinutes(1));
        _monitor.Follow(null, Start.AddMinutes(2));
        _monitor.Follow(true, Start.AddMinutes(3));
        var isUnplugged = _monitor.Follow(false, Start.AddMinutes(4));

        // Assert
        Assert.False(isUnplugged);
        Assert.Equal(Start, _monitor.PluggedInAt);
    }

    [Fact]
    public void WhenTheCarIsKnownFromBefore_ThenItsTimesStay()
    {
        // Arrange
        var monitor = new PlugMonitor(Start, Start.AddHours(-1));

        // Act
        monitor.Follow(true, Start.AddMinutes(5));

        // Assert
        Assert.Equal((Start, Start.AddHours(-1)), (monitor.PluggedInAt, monitor.UnpluggedAt));
    }
}
