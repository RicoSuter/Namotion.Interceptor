using HomeBlaze.Energy.Control;
using HomeBlaze.Energy.Control.Notices;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing.Control;

namespace HomeBlaze.Energy.Tests.Control;

/// <summary>An owner who uses the app of the charger while the manager is active.</summary>
public class OwnerTests
{
    [Theory]
    [InlineData(ExternalChange.RespectUntilNotReady)]
    [InlineData(ExternalChange.RespectUntilModeChanged)]
    public async Task WhenTheOwnerPausesTheCar_ThenItIsLeftAloneAndItsLimitIsRestored(ExternalChange setting)
    {
        // Arrange
        await using var house = await StartWithChargingCarAsync(setting);

        // Act
        Pause(house);
        await house.RunAsync(120);

        // Assert
        Assert.Equal("16 A", house.TakeCommands());
        Assert.Equal((true, LoadControlState.LeftToOwner), (house.Charger.Situation.IsPaused, house.Load.Control));
        Assert.Single(house.Events, entry => entry.Kind == ControlEventKind.SwitchedOffByOthers);
        Assert.Empty(house.Data.GetDeviceFiles());

        // Act: he lets it charge again, which is his decision as well.
        house.Charger.Situation = house.Charger.Situation with { IsPaused = false };
        await house.RunAsync(60);

        // Assert
        Assert.Equal(string.Empty, house.TakeCommands());

        // Act: the next car.
        house.Charger.Situation = house.Charger.Situation with { IsPluggedIn = false };
        await house.RunAsync(5);
        house.Charger.Situation = house.Charger.Situation with { IsPluggedIn = true };
        house.Production = 0m;
        await house.RunAsync(5);

        // Assert
        Assert.Equal(setting == ExternalChange.RespectUntilNotReady, house.Charger.Situation.IsPaused);
        if (setting == ExternalChange.RespectUntilModeChanged)
        {
            house.Load.Mode = FlexibleLoadMode.Normal;
            await house.RunAsync(1);
            house.Load.Mode = FlexibleLoadMode.Optimize;
            await house.RunAsync(15);
            Assert.True(house.Charger.Situation.IsPaused);
        }
    }

    [Fact]
    public async Task WhenTheSettingIsOverride_ThenTheCarIsResumed()
    {
        // Arrange
        await using var house = await StartWithChargingCarAsync(ExternalChange.Override);

        // Act
        Pause(house);
        await house.RunAsync(5);

        // Assert
        Assert.Equal("Resume", house.TakeCommands());
        Assert.DoesNotContain(house.Events, entry => entry.Kind == ControlEventKind.SwitchedOffByOthers);
    }

    [Fact]
    public async Task WhenTheOwnerChangesTheModeAfterHisPause_ThenTheManagerResumesTheCar()
    {
        // Arrange
        await using var house = await StartWithChargingCarAsync(ExternalChange.RespectUntilNotReady);
        Pause(house);
        await house.RunAsync(10);

        // Act
        house.Load.Mode = FlexibleLoadMode.Fast;
        await house.RunAsync(5);

        // Assert
        Assert.False(house.Charger.Situation.IsPaused);
        Assert.Equal(16, house.Charger.Situation.Current);
    }

    [Fact]
    public async Task WhenTheHostRestarts_ThenThePauseOfTheOwnerIsStillRespected()
    {
        // Arrange
        await using var house = await StartWithChargingCarAsync(ExternalChange.RespectUntilNotReady);
        Pause(house);
        await house.RunAsync(10);
        house.TakeCommands();

        // Act
        house.Start();
        await house.RunAsync(60);

        // Assert
        Assert.Equal(string.Empty, house.TakeCommands());
        Assert.Equal(LoadControlState.LeftToOwner, house.Load.Control);
    }

    [Fact]
    public async Task WhenTheOwnerLowersTheLimit_ThenItIsNeverExceededAndShown()
    {
        // Arrange
        await using var house = await StartWithChargingCarAsync(ExternalChange.RespectUntilNotReady);

        // Act
        house.Charger.Situation = house.Charger.Situation with { Current = 8 };
        house.Production = 12_000m;
        await house.RunAsync(20);

        // Assert
        Assert.Equal(8, house.Charger.Situation.Current);
        Assert.Equal(ControlTexts.LimitChanged(house.Load, 5520m), house.Load.ControlMessage);
        Assert.Single(house.Events, entry => entry.Kind == ControlEventKind.LimitChangedByOthers);
        house.Manager.IsEnabled = false;
        await house.RunAsync(10);
        Assert.Equal(8, house.Charger.Situation.Current);
    }

    [Fact]
    public async Task WhenAReadingShowsAnOldPauseOnce_ThenTheCarStaysWithTheManager()
    {
        // Arrange: only one poll sees the pause.
        await using var house = await StartWithChargingCarAsync(ExternalChange.RespectUntilNotReady);
        Pause(house);
        await house.RunUntilAsync(() => house.Charger.IsPaused == true);
        house.Charger.Situation = house.Charger.Situation with { IsPaused = false };

        // Act
        await house.RunAsync(10);

        // Assert
        Assert.Equal(string.Empty, house.TakeCommands());
        Assert.Equal(LoadControlState.Steering, house.Load.Control);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(12)]
    public async Task WhenTheOwnerSetsALimitWhileTheCarStaysOffWithoutControl_ThenItIsKept(int limit)
    {
        // Arrange: 10 A were sent, then 8 A, and the pause before a reading has shown them. Nothing is sent anymore after that.
        await using var house = await StartWithChargingCarAsync(ExternalChange.RespectUntilNotReady);
        house.Production = 6000m;
        await house.RunUntilAsync(() => house.Charger.Situation.Current == 8);
        house.Load.Mode = FlexibleLoadMode.Off;
        await house.RunUntilAsync(() => house.Charger.Situation.IsPaused);
        house.Manager.IsEnabled = false;
        await house.RunAsync(10);
        house.TakeCommands();

        // Act
        house.Charger.Situation = house.Charger.Situation with { Current = limit };
        await house.RunAsync(30);

        // Assert
        Assert.Equal((string.Empty, LoadControlState.KeptOff), (house.TakeCommands(), house.Load.Control));
        house.Start();
        house.Load.Mode = FlexibleLoadMode.Normal;
        await house.RunAsync(10);
        Assert.Equal("Resume", house.TakeCommands());
        Assert.Equal((false, limit), (house.Charger.Situation.IsPaused, house.Charger.Situation.Current));
    }

    private static void Pause(ControlledHouse house) => house.Charger.Situation = house.Charger.Situation with { IsPaused = true };

    private static async Task<ControlledHouse> StartWithChargingCarAsync(ExternalChange setting)
    {
        var house = new ControlledHouse { Production = 7500m };
        house.Load.ExternalChange = setting;
        await house.RunUntilAsync(() => house.Charger.Situation.Current == 10);
        await house.RunAsync(10);
        house.TakeCommands();
        return house;
    }
}
