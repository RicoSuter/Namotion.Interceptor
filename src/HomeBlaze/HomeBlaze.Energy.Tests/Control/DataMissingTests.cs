using HomeBlaze.Energy.Control;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing.Control;

namespace HomeBlaze.Energy.Tests.Control;

/// <summary>Meters that are gone, silent or wrong while a car follows the sun.</summary>
public class DataMissingTests
{
    [Theory]
    [InlineData(WhenDataMissing.Normal, false, 16, null)]
    [InlineData(WhenDataMissing.Minimum, false, 6, 4140)]
    [InlineData(WhenDataMissing.Off, true, 10, 0)]
    public async Task WhenTheGridMeterIsMissing_ThenTheLoadDoesWhatItsSettingSays(
        WhenDataMissing setting, bool isPaused, int current, int? requestedPower)
    {
        // Arrange
        await using var house = await StartWithChargingCarAsync();
        house.Load.WhenDataMissing = setting;

        // Act: for three minutes, everything stays as it is.
        house.IsGridReachable = false;
        await house.RunAsync(2.5);
        Assert.Equal((false, 10, ControlState.Active), (house.Charger.Situation.IsPaused, house.Charger.Situation.Current, house.Manager.Control));
        await house.RunAsync(5);

        // Assert
        Assert.Equal((isPaused, current), (house.Charger.Situation.IsPaused, house.Charger.Situation.Current));
        Assert.Equal((ControlState.DataMissing, (decimal?)requestedPower), (house.Manager.Control, house.Load.RequestedPower));
        Assert.Contains("Grid meter 1 ('/Grid/Meter/Power') is offline.", house.Manager.ControlMessage, StringComparison.Ordinal);

        // Act
        house.IsGridReachable = true;
        await house.RunAsync(20);

        // Assert: one event each, and the car follows the sun again.
        Assert.Equal(
            [ControlEventKind.DataMissing, ControlEventKind.DataComplete],
            house.Events.Select(entry => entry.Kind).Where(kind => kind is ControlEventKind.DataMissing or ControlEventKind.DataComplete));
        Assert.Equal((false, 10), (house.Charger.Situation.IsPaused, house.Charger.Situation.Current));
        Assert.Equal((ControlState.Active, null), (house.Manager.Control, house.Manager.ControlMessage));
    }

    [Fact]
    public async Task WhenTheModeIsOff_ThenTheCarStaysOffAlsoWithoutData()
    {
        // Arrange
        await using var house = await HandBackTests.StartWithPausedCarAsync();
        house.Load.Mode = FlexibleLoadMode.Off;

        // Act
        house.IsGridReachable = false;
        await house.RunAsync(60);

        // Assert
        Assert.Equal(string.Empty, house.TakeCommands());
        Assert.True(house.Charger.Situation.IsPaused);
    }

    [Fact]
    public async Task WhenTheGridMeterStandsStill_ThenTheCarIsGivenBackAtOnceAndTheAlarmEndsWithTheNextChange()
    {
        // Arrange
        await using var house = await StartWithChargingCarAsync();
        house.TakeCommands();

        // Act: it still answers, but always with the same power, when the sun goes down. There is no waiting time once that is noticed.
        house.Stepped = () => Assert.False(
            house.Manager is { Control: ControlState.Active, ControlMessage: { } message } && message.Contains("stand still", StringComparison.Ordinal));
        house.IsGridFrozen = true;
        house.Production = 6000m;
        await house.RunAsync(5);
        house.Load.Mode = FlexibleLoadMode.Off;
        await house.RunUntilAsync(() => house.Manager.Control == ControlState.DataMissing, 15);

        // Assert
        Assert.Contains("stand still", house.Manager.ControlMessage, StringComparison.Ordinal);
        house.Load.Mode = FlexibleLoadMode.Optimize;
        await house.RunAsync(2);
        Assert.Equal((false, 16), (house.Charger.Situation.IsPaused, house.Charger.Situation.Current));

        // Act
        house.IsGridFrozen = false;
        await house.RunAsync(1);

        // Assert
        Assert.Equal(ControlState.Active, house.Manager.Control);
    }

    [Fact]
    public async Task WhenOnlyThePowerOfTheChargerIsMissing_ThenOnlyThisLoadIsGivenBack()
    {
        // Arrange
        await using var house = new ControlledHouse("First", "Second");
        house.Production = 12_000m;
        await house.RunAsync(20);
        Assert.All(house.Chargers.Values, charger => Assert.Equal(8, charger.Situation.Current));
        Assert.DoesNotContain(house.Commands, command => command.Command == "Pause");

        // Act
        house.Chargers["First"].ReportsNoPower = true;
        await house.RunAsync(10);

        // Assert
        Assert.Equal((16, 6), (house.Chargers["First"].Situation.Current, house.Chargers["Second"].Situation.Current));
        Assert.Contains("reports no power", house.GetLoad("First").ControlMessage, StringComparison.Ordinal);
        Assert.Equal(ControlState.Active, house.Manager.Control);
    }

    [Fact]
    public async Task WhenTheManagerStartsBeforeItsMeter_ThenACharingCarIsLeftAloneUntilItIsThere()
    {
        // Arrange
        await using var house = new ControlledHouse();
        house.IsGridReachable = false;

        // Act
        await house.RunAsync(2);

        // Assert
        Assert.Equal((string.Empty, 16), (house.TakeCommands(), house.Charger.Situation.Current));
        house.IsGridReachable = true;
        await house.RunAsync(15);
        Assert.True(house.Charger.Situation.IsPaused);
    }

    /// <summary>A car that charges with 10 A from the sun.</summary>
    private static async Task<ControlledHouse> StartWithChargingCarAsync()
    {
        var house = new ControlledHouse { Production = 7500m };
        await house.RunUntilAsync(() => house.Charger.Situation.Current == 10);
        await house.RunAsync(5);
        return house;
    }
}
