using HomeBlaze.Energy.Control.Steering;
using Microsoft.Extensions.Time.Testing;

namespace HomeBlaze.Energy.Tests.Control.Steering;

public class StartMonitorTests
{
    private const decimal IdlePower = 690m;

    private readonly FakeTimeProvider _time = new();
    private readonly StartMonitor _monitor;

    public StartMonitorTests()
    {
        _monitor = new StartMonitor(_time);
    }

    [Fact]
    public void WhenADeviceDrawsNothingAfterItWasSwitchedOnAgain_ThenItDidNotStart()
    {
        // Arrange
        Follow(minutes: 30, isSwitchedOff: true, power: 0m);

        // Act & Assert: the first readings after the command are not known yet.
        Follow(minutes: 2, power: null);
        Follow(minutes: 2.5, power: 5m);
        Assert.False(_monitor.DidNotStart);
        Follow(minutes: 1, power: 5m);
        Assert.True(_monitor.DidNotStart);
        _monitor.Reset();
        Assert.False(_monitor.DidNotStart);
    }

    [Fact]
    public void WhenTheStartHasToWait_ThenThisTimeDoesNotCount()
    {
        // Act: the manager asks for power, but the device is still held off until it has shown a lower limit.
        Follow(minutes: 20, isSwitchedOff: true, power: 0m);
        Follow(minutes: 4, power: 0m);

        // Assert
        Assert.False(_monitor.DidNotStart);
    }

    [Fact]
    public void WhenTheDeviceHasDrawnPower_ThenAFullCarIsNoFailure()
    {
        // Arrange
        Follow(minutes: 1, isSwitchedOff: true, power: 0m);
        Follow(minutes: 3, power: 4140m);

        // Act
        Follow(minutes: 30, power: 0m);

        // Assert
        Assert.False(_monitor.DidNotStart);
    }

    [Fact]
    public void WhenTheDeviceWasNeverSwitchedOff_ThenItIsNoFailure()
    {
        // Act
        Follow(minutes: 30, power: 0m);

        // Assert
        Assert.False(_monitor.DidNotStart);
    }

    [Fact]
    public void WhenNoPowerIsAsked_ThenTheTimeBeginsLater()
    {
        // Arrange
        Follow(minutes: 1, isSwitchedOff: true, power: 0m);
        Follow(minutes: 30, isAsked: false, power: 0m);

        // Act & Assert
        Follow(minutes: 4.5, power: 0m);
        Assert.False(_monitor.DidNotStart);
        Follow(minutes: 1, power: 0m);
        Assert.True(_monitor.DidNotStart);
    }

    private void Follow(double minutes, decimal? power, bool isSwitchedOff = false, bool isAsked = true)
    {
        for (var time = 0d; time < minutes; time += 0.5)
        {
            _time.Advance(TimeSpan.FromSeconds(30));
            _monitor.Follow(isSwitchedOff, isAsked, power, IdlePower);
        }
    }
}
