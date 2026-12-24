using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Control;
using HomeBlaze.Energy.Control.Notices;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Site;
using HomeBlaze.Energy.Tests.Testing.Control;
using HomeBlaze.Energy.Tests.Testing.Graph;

namespace HomeBlaze.Energy.Tests.Control;

/// <summary>Several energy managers in the same host.</summary>
public class OwnershipTests
{
    [Theory]
    [InlineData("/Car", "/Grid/Meter/Power", "/Grid/Meter/Power")]
    [InlineData("/Car", "/Grid/Meter/UnrecordedPower", null)]
    [InlineData("/Second", "/Grid/Meter/Power", "/Grid/Meter/Power")]
    public async Task WhenTwoManagersShareSomething_ThenTheSecondOneControlsNothing(string chargerPath, string meterPath, string? conflict)
    {
        // Arrange
        await using var house = new ControlledHouse("Car", "Second");
        house.RemoveLoad("Second");
        await house.RunAsync(1);
        var other = AddManager(house, chargerPath, conflict is null ? "/Grid/Meter/BatteryPower" : meterPath);
        var loop = house.CreateLoop(other);

        // Act
        await ControlledHouse.StepAsync(loop);

        // Assert
        Assert.Equal((ControlState.Error, ControlState.Active), (other.Control, house.Manager.Control));
        Assert.Equal($"{ControlTexts.UsedByOther("Energy")} ({conflict ?? "/Car"})", other.ControlMessage);
        Assert.Empty(loop.Loads);

        // Act: the first one lets go.
        house.Manager.IsEnabled = false;
        await house.RunAsync(10);
        await ControlledHouse.StepAsync(loop);

        // Assert
        Assert.Equal(ControlState.Off, house.Manager.Control);
        Assert.NotEqual(ControlState.Error, other.Control);
        Assert.Single(loop.Loads);
    }

    [Fact]
    public async Task WhenTheDeviceOfAManagerGoesToAnother_ThenTheNextOneWaitsUntilItIsGivenBack()
    {
        // Arrange: the second one is in the configuration file that replaces the first one.
        await using var house = await HandBackTests.StartWithPausedCarAsync();
        var other = AddManager(house, "/Car", "/Grid/Meter/Power");
        var loop = house.CreateLoop(other);
        house.Manager.IsEnabled = false;
        await house.ControlAsync();

        // Act
        await ControlledHouse.StepAsync(loop);

        // Assert
        Assert.Equal(ControlState.Starting, other.Control);
        Assert.Equal($"{ControlTexts.WaitingForOther("Energy")} (/Car)", other.ControlMessage);

        // Act
        await house.RunAsync(10);
        await ControlledHouse.StepAsync(loop);

        // Assert
        Assert.Equal(ControlState.Active, other.Control);
    }

    [Fact]
    public async Task WhenAManagerIsReplacedWhileItsChargerIsOffline_ThenTheNextOneContinues()
    {
        // Arrange
        await using var house = await HandBackTests.StartWithPausedCarAsync();
        house.Charger.Situation = house.Charger.Situation with { IsOffline = true };
        await house.RunAsync(2);
        await house.Loop.StopAsync(CancellationToken.None);
        house.Remove(EnergyTestHost.ManagerName);

        // Act
        var other = AddManager(house, "/Car", "/Grid/Meter/Power");
        house.Loop = house.CreateLoop(other);
        house.Charger.Situation = house.Charger.Situation with { IsOffline = false };
        other.IsEnabled = false;
        await house.RunAsync(15);

        // Assert
        Assert.Equal((false, 13), (house.Charger.Situation.IsPaused, house.Charger.Situation.Current));
        Assert.Empty(house.Data.GetDeviceFiles());
    }

    [Fact]
    public async Task WhenTheManagerOfADeviceIsGone_ThenAnyOtherGivesItBackAfterSomeMinutes()
    {
        // Arrange
        await using var house = await HandBackTests.StartWithPausedCarAsync();
        var other = house.AddManager("Other");
        house.Start();
        house.Loop = house.CreateLoop(other);
        house.Remove(EnergyTestHost.ManagerName);

        // Act & Assert: the one that steered it could still start.
        await house.RunAsync(4);
        Assert.Equal(string.Empty, house.TakeCommands());
        Assert.False(house.Loop.IsIdle);
        await house.RunAsync(10);
        Assert.Equal("Resume, 13 A", house.TakeCommands());
        Assert.Empty(house.Data.GetDeviceFiles());
        Assert.True(house.Loop.IsIdle);
    }

    [Fact]
    public async Task WhenADisabledManagerKeepsADeviceOff_ThenAnotherOneCanStillHaveIt()
    {
        // Arrange
        await using var house = await HandBackTests.StartWithPausedCarAsync();
        house.Load.Mode = FlexibleLoadMode.Off;
        await house.RunAsync(2);
        house.Manager.IsEnabled = false;
        await house.RunAsync(5);
        Assert.Equal((ControlState.Off, LoadControlState.KeptOff), (house.Manager.Control, house.Load.Control));

        // Act
        var other = AddManager(house, "/Car", "/Grid/Meter/Power");
        other.Loads["Car"].Mode = FlexibleLoadMode.Normal;
        var loop = house.CreateLoop(other);
        await ControlledHouse.StepAsync(loop);
        await house.RunAsync(5);

        // Assert
        Assert.Equal(ControlState.Active, other.Control);
        Assert.Equal((false, 13), (house.Charger.Situation.IsPaused, house.Charger.Situation.Current));
        Assert.Equal(LoadControlState.NotControlled, house.Load.Control);
    }

    [Fact]
    public async Task WhenTwoLoadsHaveTheSameDevice_ThenNothingIsControlled()
    {
        // Arrange
        await using var house = new ControlledHouse();
        house.Manager.Loads = new Dictionary<string, FlexibleLoadAdapter>(house.Manager.Loads) { ["Again"] = new ChargerLoad { ChargerPath = "/Car" } };

        // Act
        await house.RunAsync(30);

        // Assert
        Assert.Equal(ControlState.Error, house.Manager.Control);
        Assert.Empty(house.Commands);
    }

    private static EnergyManager AddManager(ControlledHouse house, string chargerPath, string meterPath)
    {
        var manager = house.AddManager("Other");
        manager.Site = new EnergySite { GridMeters = [new PowerMeterReference { Path = meterPath }] };
        manager.Loads = new Dictionary<string, FlexibleLoadAdapter> { ["Car"] = new ChargerLoad { ChargerPath = chargerPath } };
        (manager.Mode, manager.IsEnabled) = (EnergyManagerMode.Active, true);
        return manager;
    }
}
