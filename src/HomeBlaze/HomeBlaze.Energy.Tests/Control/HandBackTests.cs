using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Control;
using HomeBlaze.Energy.Control.Notices;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing.Control;

namespace HomeBlaze.Energy.Tests.Control;

/// <summary>Every way in which the control of a paused car can end.</summary>
public class HandBackTests
{
    public static TheoryData<string> Ends() => ["disabled", "simulation", "removed", "replaced", "invalid", "unknown mode", "stopped"];

    [Theory]
    [MemberData(nameof(Ends))]
    public async Task WhenTheControlEnds_ThenTheCarChargesWithTheLimitOfItsOwner(string end)
    {
        // Arrange
        await using var house = await StartWithPausedCarAsync();

        // Act
        await EndAsync(house, end);

        // Assert: within the change interval and a step, with one command each.
        await house.RunAsync(1.5);
        Assert.Equal((false, 13), (house.Charger.Situation.IsPaused, house.Charger.Situation.Current));
        await house.RunAsync(10);
        Assert.Equal("Resume, 13 A", house.TakeCommands());
        Assert.Empty(house.Data.GetDeviceFiles());
        Assert.Empty(house.Loop.Loads);
        await house.RunAsync(60);
        Assert.Equal(string.Empty, house.TakeCommands());
    }

    [Fact]
    public async Task WhenTheControlEndsWithALongChangeInterval_ThenTheCarDoesNotWaitForIt()
    {
        // Arrange
        await using var house = await StartWithPausedCarAsync();
        house.Manager.Timing.ChangeInterval = TimeSpan.FromHours(2);
        await house.RunAsync(2);

        // Act
        await EndAsync(house, "disabled");
        await house.RunAsync(1.5);

        // Assert
        Assert.Equal((false, 13), (house.Charger.Situation.IsPaused, house.Charger.Situation.Current));
    }

    [Theory]
    [InlineData("disabled")]
    [InlineData("simulation")]
    [InlineData("invalid")]
    [InlineData("unknown mode")]
    [InlineData("stopped")]
    public async Task WhenTheModeIsOff_ThenTheCarStaysOffUntilTheModeChanges(string end)
    {
        // Arrange
        await using var house = await StartWithPausedCarAsync();
        house.Load.Mode = FlexibleLoadMode.Off;
        await house.RunAsync(2);

        // Act
        await EndAsync(house, end);
        await house.RunAsync(60);

        // Assert
        Assert.Equal(string.Empty, house.TakeCommands());
        Assert.True(house.Charger.Situation.IsPaused);
        Assert.Single(house.Data.GetDeviceFiles());

        // Act
        house.Manager.IsEnabled = false;
        house.SetLoad("Car", load => load.Mode = FlexibleLoadMode.Normal);
        await house.RunAsync(10);

        // Assert
        Assert.Equal("Resume, 13 A", house.TakeCommands());
        Assert.Empty(house.Data.GetDeviceFiles());
    }

    [Fact]
    public async Task WhenTheControlEndsInModeOff_ThenTheLoadSaysWhatStays()
    {
        // Arrange
        await using var house = await StartWithPausedCarAsync();
        house.Load.Mode = FlexibleLoadMode.Off;
        await house.RunAsync(2);

        // Act
        house.Manager.IsEnabled = false;
        await house.RunAsync(10);

        // Assert
        Assert.Equal((LoadControlState.KeptOff, 0m), (house.Load.Control, house.Load.RequestedPower));
        Assert.Equal(
            ControlTexts.KeptOff,
            house.Load.ControlMessage);
        Assert.Equal((true, 6), (house.Charger.Situation.IsPaused, house.Charger.Situation.Current));
    }

    [Fact]
    public async Task WhenTheOwnerLetsTheCarChargeAgainAfterTheControlHasEndedInModeOff_ThenTheLoadDoesNotSayThatItStaysOff()
    {
        // Arrange
        await using var house = await StartWithPausedCarAsync();
        house.Load.Mode = FlexibleLoadMode.Off;
        await house.RunAsync(2);
        house.Manager.IsEnabled = false;
        await house.RunAsync(10);
        house.TakeCommands();

        // Act
        house.Charger.Situation = house.Charger.Situation with { IsPaused = false };
        await house.RunAsync(10);

        // Assert
        Assert.Equal(string.Empty, house.TakeCommands());
        Assert.Equal(
            ControlTexts.KeptOff,
            house.Load.ControlMessage);
    }

    [Fact]
    public async Task WhenTheChargerIsLockedBeforeModeOffCanPauseTheCar_ThenTheLoadDoesNotSayThatItStaysOff()
    {
        // Arrange
        await using var house = new ControlledHouse { Production = 6000m };
        await house.RunUntilAsync(() => house.Charger.Situation.Current == 8);
        await house.RunAsync(10);

        // Act
        house.Load.Mode = FlexibleLoadMode.Off;
        house.Charger.Situation = house.Charger.Situation with { Status = VehicleChargerControlStatus.Locked };
        house.Charger.Poll();
        await house.RunAsync(10);

        // Assert
        Assert.Equal((false, LoadControlState.KeptOff), (house.Charger.Situation.IsPaused, house.Load.Control));
        Assert.StartsWith(ControlTexts.KeptOff, house.Load.ControlMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheChargerIsNotReadyInModeOff_ThenTheCarStaysOff()
    {
        // Arrange
        await using var house = await StartWithPausedCarAsync();
        house.Load.Mode = FlexibleLoadMode.Off;

        // Act
        house.Charger.Situation = house.Charger.Situation with { Status = VehicleChargerControlStatus.Locked };
        await house.RunAsync(30);

        // Assert
        Assert.Equal((LoadControlState.KeptOff, 0m), (house.Load.Control, house.Load.RequestedPower));
        Assert.StartsWith(ControlTexts.KeptOff, house.Load.ControlMessage, StringComparison.Ordinal);
        Assert.EndsWith("The wallbox is locked.", house.Load.ControlMessage, StringComparison.Ordinal);
        Assert.Equal(string.Empty, house.TakeCommands());
        Assert.True(house.Charger.Situation.IsPaused);
        Assert.Single(house.Data.GetDeviceFiles());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenTheChargerCannotBeReachedAtTheEnd_ThenItIsGivenBackWhenItIsBack(bool isOnlyTheCloudDown)
    {
        // Arrange
        await using var house = await StartWithPausedCarAsync();
        house.Charger.IsReachable = !isOnlyTheCloudDown;
        house.Charger.Situation = house.Charger.Situation with { IsOffline = !isOnlyTheCloudDown };
        house.RemoveLoad("Car");
        await house.RunAsync(600);

        // Assert: only when the cloud does not know that the charger is offline, the commands are tried, each time both.
        Assert.InRange(house.Commands.Count, 0, isOnlyTheCloudDown ? 2 * 65 : 0);
        Assert.Contains("(/Car)", house.Manager.ControlMessage, StringComparison.Ordinal);
        house.TakeCommands();

        // Act
        house.Charger.IsReachable = true;
        house.Charger.Situation = house.Charger.Situation with { IsOffline = false };

        // Assert: a poll and a step later.
        await house.RunAsync(2.5);
        Assert.Equal("Resume, 13 A", house.TakeCommands());
        await house.RunAsync(10);
        Assert.Empty(house.Data.GetDeviceFiles());
    }

    [Fact]
    public async Task WhenACarIsUnplugged_ThenTheLimitIsRestoredAndTheNextCarBeginsAgain()
    {
        // Arrange
        await using var house = await StartWithPausedCarAsync();

        // Act
        house.Charger.Situation = house.Charger.Situation with { IsPluggedIn = false, IsPaused = false };
        await house.RunAsync(10);

        // Assert
        Assert.Equal("13 A", house.TakeCommands());
        Assert.Empty(house.Data.GetDeviceFiles());
        Assert.Equal(LoadControlState.NotControlled, house.Load.Control);

        // Act: the next car begins to charge by itself.
        house.Charger.Situation = house.Charger.Situation with { IsPluggedIn = true };
        await house.RunAsync(2);

        // Assert: without sun, it is paused in the first cycle that knows it.
        Assert.Equal("Pause", house.TakeCommands());
    }

    [Fact]
    public async Task WhenTheSettingIsOn_ThenChargingAtOnceOnlyCountsForOneCar()
    {
        // Arrange
        await using var house = new ControlledHouse("First", "Second", "Third");
        house.GetLoad("First").Mode = FlexibleLoadMode.Normal;
        house.GetLoad("Second").Mode = FlexibleLoadMode.Off;
        house.SetLoad("Third", load => (load.Mode, load.ReturnToOptimizeOnUnplug) = (FlexibleLoadMode.Normal, false));
        await house.RunAsync(5);

        // Act
        foreach (var charger in house.Chargers.Values)
        {
            charger.Situation = charger.Situation with { IsPluggedIn = false };
        }

        await house.RunAsync(5);

        // Assert
        Assert.Equal(
            [FlexibleLoadMode.Optimize, FlexibleLoadMode.Off, FlexibleLoadMode.Normal], house.Manager.Loads.Values.Select(load => load.Mode));
        Assert.Equal(["First", "Second", "Third"], house.Events.Where(entry => entry.Kind == ControlEventKind.Unplugged).Select(entry => entry.LoadName!).Order());
    }

    [Fact]
    public async Task WhenTheOwnerChoosesNormalAfterUnplugging_ThenItCountsForTheNextCar()
    {
        // Arrange
        await using var house = await StartWithPausedCarAsync();
        house.Charger.Situation = house.Charger.Situation with { IsPluggedIn = false };
        await house.RunUntilAsync(() => house.Charger.IsPluggedIn == false);

        // Act: before a second reading has confirmed that no car is there.
        house.Load.Mode = FlexibleLoadMode.Normal;
        await house.RunAsync(10);

        // Assert
        Assert.Contains(house.Events, entry => entry.Kind == ControlEventKind.Unplugged);
        Assert.Equal(FlexibleLoadMode.Normal, house.Load.Mode);

        // Act: that car.
        house.Charger.Situation = house.Charger.Situation with { IsPluggedIn = true };
        await house.RunAsync(5);
        house.Charger.Situation = house.Charger.Situation with { IsPluggedIn = false };
        await house.RunAsync(5);

        // Assert
        Assert.Equal(FlexibleLoadMode.Optimize, house.Load.Mode);
    }

    [Fact]
    public async Task WhenTheLoadIsInModeNormal_ThenItIsGivenBackButStaysWithTheManager()
    {
        // Arrange
        await using var house = await StartWithPausedCarAsync();

        // Act
        house.Load.Mode = FlexibleLoadMode.Normal;
        await house.RunAsync(10);

        // Assert
        Assert.Equal("Resume, 13 A", house.TakeCommands());
        Assert.Empty(house.Data.GetDeviceFiles());
        Assert.Equal((LoadControlState.NotControlled, ControlState.Active), (house.Load.Control, house.Manager.Control));
    }

    /// <summary>A car that its owner has limited to 13 A charges with 6 A until it is paused.</summary>
    internal static async Task<ControlledHouse> StartWithPausedCarAsync()
    {
        var house = new ControlledHouse();
        house.Charger.Situation = house.Charger.Situation with { Current = 13 };
        house.Charger.Poll();
        await house.RunUntilAsync(() => house.Charger.Situation.IsPaused);
        Assert.Equal("6 A, Pause", house.TakeCommands());
        await house.RunAsync(5);
        return house;
    }

    private static async Task EndAsync(ControlledHouse house, string end)
    {
        switch (end)
        {
            case "disabled":
                house.Manager.IsEnabled = false;
                break;
            case "simulation":
                house.Manager.Mode = EnergyManagerMode.Simulation;
                break;
            case "removed":
                house.RemoveLoad("Car");
                break;
            case "replaced":
                // The entry leads to another charger, whose device does not exist yet.
                house.SetLoad("Car", load => (load.ChargerPath, load.Mode) = ("/Other", house.Load.Mode));
                break;
            case "invalid":
                house.Load.Circuit = "Unknown";
                break;
            case "unknown mode":
                house.Manager.Mode = (EnergyManagerMode)7;
                break;
            case "stopped":
                await house.RestartAsync();
                house.Manager.IsEnabled = false;
                break;
        }
    }
}
