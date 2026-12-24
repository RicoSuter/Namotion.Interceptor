using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing.Control;
using HomeBlaze.Energy.Tests.Testing.Graph;

namespace HomeBlaze.Energy.Tests.Control;

/// <summary>A cable of 16 A that only the manager protects.</summary>
public class CircuitControlTests
{
    [Fact]
    public async Task WhenASecondCarMayStart_ThenItWaitsUntilTheFirstOneHasShownItsLowerCurrent()
    {
        // Arrange
        await using var house = new ControlledHouse("First", "Second") { Production = 20_000m };
        house.SetCable(16m);
        SetPluggedIn(house, "Second", false);
        await house.RunAsync(30);
        Assert.Equal(16, GetCurrent(house));

        // Act
        SetPluggedIn(house, "Second", true);
        var overload = TimeSpan.Zero;
        house.Stepped = () => overload += GetCurrent(house) > 16 ? TimeSpan.FromSeconds(30) : TimeSpan.Zero;
        await house.RunAsync(60);

        // Assert: only the new car that begins by itself is too much, until a poll shows it.
        Assert.InRange(overload, TimeSpan.Zero, TimeSpan.FromMinutes(2));
        Assert.All(house.Chargers.Values, charger => Assert.Equal((8, false), (charger.Situation.Current, charger.Situation.IsPaused)));
    }

    [Fact]
    public async Task WhenTheLowerCurrentOfTheFirstCarGetsLost_ThenTheSecondOneStillWaitsForIt()
    {
        // Arrange: the owner of the second charger allows only 6 A, so that it needs no lower current before it can start.
        await using var house = new ControlledHouse("First", "Second") { Production = 20_000m };
        house.Chargers["Second"].Situation = house.Chargers["Second"].Situation with { Current = 6 };
        house.SetCable(16m);
        house.GetLoad("Second").Mode = FlexibleLoadMode.Off;
        await house.RunAsync(30);
        Assert.Equal(16, GetCurrent(house));
        var lost = 0;
        house.Chargers["First"].Respond = _ => lost++ < 2 ? CommandResult.AcceptedButLost : CommandResult.Accepted;

        // Act
        var highest = 0m;
        house.Stepped = () => highest = Math.Max(highest, GetCurrent(house));
        house.GetLoad("Second").Mode = FlexibleLoadMode.Optimize;
        await house.RunAsync(60);

        // Assert
        Assert.Equal(16, highest);
        Assert.True(lost > 2);
        Assert.Equal(
            [(10, false), (6, false)], house.Chargers.Values.Select(charger => (charger.Situation.Current, charger.Situation.IsPaused)));
    }

    [Fact]
    public async Task WhenAChargerDoesNotFollowALowerCurrent_ThenTheOtherOneIsReduced()
    {
        // Arrange: both charge with 8 A.
        await using var house = new ControlledHouse("First", "Second") { Production = 20_000m };
        house.SetCable(16m);
        house.GetLoad("First").ReportingDelay = TimeSpan.FromMinutes(2);
        await house.RunAsync(60);
        Assert.Equal((8, 8), (house.Chargers["First"].Situation.Current, house.Chargers["Second"].Situation.Current));

        // Act: somebody raises the first one, and its cloud loses every command from now on.
        house.Chargers["First"].Respond = _ => CommandResult.AcceptedButLost;
        house.Chargers["First"].Situation = house.Chargers["First"].Situation with { Current = 16 };
        await house.RunAsync(8);

        // Assert
        Assert.True(house.Chargers["Second"].Situation.IsPaused, house.Describe());
    }

    [Fact]
    public async Task WhenTheSurplusIsMissing_ThenTheCarsShareTheCable()
    {
        // Arrange
        await using var house = new ControlledHouse("First", "Second");
        house.SetCable(16m);
        await house.RunUntilAsync(() => house.Chargers.Values.All(charger => charger.Situation.IsPaused));
        house.IsGridReachable = false;

        // Act
        var highest = 0m;
        house.Stepped = () => highest = Math.Max(highest, GetCurrent(house));
        await house.RunAsync(60);

        // Assert: they run by themselves, but never with more than the cable can carry.
        Assert.Equal(16, highest);
        Assert.All(house.Chargers.Values, charger => Assert.Equal((8, false), (charger.Situation.Current, charger.Situation.IsPaused)));
    }

    [Fact]
    public async Task WhenAFullCarIsPluggedInFirst_ThenTheSecondOneStillCharges()
    {
        // Arrange
        await using var house = new ControlledHouse("First", "Second") { Production = 20_000m };
        house.SetCable(16m);
        house.Chargers["First"].Situation = house.Chargers["First"].Situation with { WantsPower = false };
        SetPluggedIn(house, "Second", false);
        await house.RunAsync(60);

        // Act
        SetPluggedIn(house, "Second", true);
        await house.RunAsync(60);

        // Assert: the first one could resume with its minimum at any time.
        Assert.Equal((10, false), (house.Chargers["Second"].Situation.Current, house.Chargers["Second"].Situation.IsPaused));
    }

    [Fact]
    public async Task WhenACarIsInModeOff_ThenItTakesNoRoom()
    {
        // Arrange: it draws nothing, so it needs no pause.
        await using var house = new ControlledHouse("First", "Second") { Production = 20_000m };
        house.SetCable(16m);
        house.Chargers["First"].Situation = house.Chargers["First"].Situation with { WantsPower = false };
        house.GetLoad("First").Mode = FlexibleLoadMode.Off;

        // Act
        await house.RunAsync(60);

        // Assert
        Assert.Equal(16, house.Chargers["Second"].Situation.Current);
        Assert.Equal(LoadControlState.Steering, house.GetLoad("Second").Control);
    }

    [Fact]
    public async Task WhenTwoCarsInModeNormalNeedMoreThanTheCableCarries_ThenTheSecondOneSaysWhyItWaits()
    {
        // Arrange
        await using var house = new ControlledHouse("First", "Second");
        house.SetCable(20m);
        foreach (var load in house.Manager.Loads.Values)
        {
            load.Mode = FlexibleLoadMode.Normal;
        }

        house.GetLoad("Second").Priority = 2;

        // Act
        await house.RunAsync(120);

        // Assert
        Assert.Equal((16, true), (house.Chargers["First"].Situation.Current, house.Chargers["Second"].Situation.IsPaused));
        var waiting = house.GetLoad("Second");
        Assert.Equal(LoadReasonKind.LimitedByCircuit, waiting.ControlReason);
    }

    [Theory]
    [InlineData(FlexibleLoadMode.Optimize, false)]
    [InlineData(FlexibleLoadMode.Normal, false)]
    [InlineData(FlexibleLoadMode.Fast, false)]
    [InlineData(FlexibleLoadMode.Fast, true)]
    public async Task WhenAWallboxThatCannotBeReachedLeavesNoRoom_ThenTheOtherCarWaitsAndSaysWhy(FlexibleLoadMode mode, bool isRestarted)
    {
        // Arrange: the first car charges with 16 A when its cloud goes down for hours.
        await using var house = await StartWithOneCarAsync(cable: 20m, current: 16);
        house.Chargers["Second"].Situation = house.Chargers["Second"].Situation with { Current = 13 };
        house.GetLoad("Second").Mode = mode;
        if (isRestarted)
        {
            house.Start();
        }

        // Act: the second one comes home and begins by itself.
        SetPluggedIn(house, "Second", true);
        var overload = TimeSpan.Zero;
        house.Stepped = () => overload += GetCurrent(house) > 20 ? TimeSpan.FromSeconds(30) : TimeSpan.Zero;
        await house.RunAsync(6 * 60);

        // Assert
        Assert.InRange(overload, TimeSpan.Zero, TimeSpan.FromMinutes(5));
        Assert.Equal((LoadControlState.Steering, LoadReasonKind.LimitedByCircuit), (house.GetLoad("Second").Control, house.GetLoad("Second").ControlReason));
    }

    [Theory]
    [InlineData("off")]
    [InlineData("simulation")]
    [InlineData("removed")]
    [InlineData("restarted")]
    public async Task WhenAWallboxThatCannotBeReachedShowsNoPower_ThenItsCarStillCountsAfterTheControlWasOff(string interruption)
    {
        // Arrange: the first car charges with the 15 A of its owner, so nothing has to be given back. Its wallbox shows 0 W without a connection.
        await using var house = new ControlledHouse("First", "Second") { Production = 30_000m };
        house.SetCable(20m);
        var first = house.Chargers["First"];
        (first.SerialNumber, first.ShowsZeroWhenUnreachable, first.Situation) = ("123", true, first.Situation with { Current = 15 });
        SetPluggedIn(house, "Second", false);
        await house.RunAsync(30);
        first.IsReachable = false;
        await house.RunAsync(10);
        Assert.Equal((0m, 15m), (first.ChargingPower, GetCurrent(house)));

        // Act
        switch (interruption)
        {
            case "off":
                house.Manager.IsEnabled = false;
                break;
            case "simulation":
                house.Manager.Mode = EnergyManagerMode.Simulation;
                break;
            case "removed":
                house.RemoveLoad("First");
                break;
            case "restarted":
                house.Start();
                break;
        }

        await house.RunAsync(5);
        (house.Manager.IsEnabled, house.Manager.Mode) = (true, EnergyManagerMode.Active);
        house.SetLoad("First", load => load.Circuit = "Cable");
        await house.RunAsync(5);
        SetPluggedIn(house, "Second", true);
        await house.RunAsync(60);

        // Assert
        Assert.Equal(15, GetCurrent(house));
        Assert.Equal(LoadReasonKind.LimitedByCircuit, house.GetLoad("Second").ControlReason);
    }

    [Theory]
    [InlineData("just given back")]
    [InlineData("given back by a stop of the host")]
    [InlineData("given back while the control was off")]
    [InlineData("never controlled")]
    public async Task WhenAWallboxWasGivenBackBeforeItIsGone_ThenItsCarStillCounts(string before)
    {
        // Arrange: the first car is paused, gets back its 16 A and charges with them.
        await using var house = new ControlledHouse("First", "Second");
        house.SetCable(20m);
        house.Chargers["First"].SerialNumber = "123";
        SetPluggedIn(house, "Second", false);
        await house.RunUntilAsync(() => house.Chargers["First"].Situation.IsPaused);
        await house.RunAsync(5);
        if (before == "given back by a stop of the host")
        {
            await house.RestartAsync();
        }
        else
        {
            house.Manager.IsEnabled = false;
        }

        await house.RunUntilAsync(() => house.Chargers["First"].Situation is { IsPaused: false, Current: 16 });
        await house.RunAsync(before switch { "just given back" => 0.5, "given back by a stop of the host" => 0, "never controlled" => 30, _ => 3 });

        // Act
        house.Chargers["First"].IsReachable = false;
        await house.RunAsync(10);
        (house.Manager.IsEnabled, house.Production) = (true, 30_000m);
        SetPluggedIn(house, "Second", true);
        await house.RunAsync(60);

        // Assert
        Assert.Equal(16, GetCurrent(house));
        Assert.Equal(LoadReasonKind.LimitedByCircuit, house.GetLoad("Second").ControlReason);
    }

    [Fact]
    public async Task WhenAPausedCarCannotBeReachedAndTheNamesAreSwapped_ThenTheOtherCarStillGetsTheCable()
    {
        // Arrange: both cars are paused.
        await using var house = new ControlledHouse("First", "Second");
        house.SetCable(20m);
        (house.Chargers["First"].SerialNumber, house.Chargers["Second"].SerialNumber) = ("1", "2");
        await house.RunUntilAsync(() => house.Chargers.Values.All(charger => charger.Situation.IsPaused));
        await house.RunAsync(5);
        house.Chargers["First"].IsReachable = false;
        await house.RunAsync(20);

        // Act
        house.SwapChargers("First", "Second");
        house.Production = 30_000m;
        await house.RunAsync(60);

        // Assert
        Assert.Equal((16, false), (house.Chargers["Second"].Situation.Current, house.Chargers["Second"].Situation.IsPaused));
    }

    [Fact]
    public async Task WhenAWallboxThatCannotBeReachedIsRemoved_ThenTheOtherCarGetsTheWholeCable()
    {
        // Arrange
        await using var house = await StartWithOneCarAsync(cable: 16m, current: 16);
        SetPluggedIn(house, "Second", true);
        house.GetLoad("First").Mode = FlexibleLoadMode.Off;
        await house.RunAsync(30);
        Assert.True(house.Chargers["Second"].Situation.IsPaused);

        // Act
        house.RemoveLoad("First");
        await house.RunAsync(30);

        // Assert
        Assert.Equal((16, false), (house.Chargers["Second"].Situation.Current, house.Chargers["Second"].Situation.IsPaused));
    }

    [Fact]
    public async Task WhenTheHostCrashesJustAfterAStartAndTheWallboxIsGone_ThenItsLastCommandCounts()
    {
        // Arrange: it is saved only every few minutes what a car can draw.
        await using var house = new ControlledHouse("First", "Second") { Production = 30_000m };
        house.SetCable(20m);
        house.Chargers["First"].SerialNumber = "123";
        house.GetLoad("First").MaximumCurrent = 15;
        SetPluggedIn(house, "Second", false);
        house.Production = 0m;
        await house.RunUntilAsync(() => house.Chargers["First"].Situation.IsPaused);
        await house.RunAsync(15);
        house.Production = 30_000m;
        await house.RunUntilAsync(() => house.Commands[^1].Command == "15 A");

        // Act
        house.Start();
        house.Chargers["First"].IsReachable = false;
        SetPluggedIn(house, "Second", true);
        await house.RunAsync(60);

        // Assert
        Assert.Equal(15, GetCurrent(house));
        Assert.Equal(LoadReasonKind.LimitedByCircuit, house.GetLoad("Second").ControlReason);
    }

    [Theory]
    [InlineData(FlexibleLoadMode.Optimize, false)]
    [InlineData(FlexibleLoadMode.Normal, false)]
    [InlineData(FlexibleLoadMode.Fast, false)]
    [InlineData(FlexibleLoadMode.Optimize, true)]
    public async Task WhenAWallboxThatCannotBeReachedLeavesSomeRoom_ThenTheOtherCarGetsIt(FlexibleLoadMode mode, bool isRestarted)
    {
        // Arrange: the first car charges with 8 A.
        await using var house = await StartWithOneCarAsync(cable: 20m, current: 8);
        house.GetLoad("Second").Mode = mode;
        if (isRestarted)
        {
            house.Start();
        }

        // Act
        SetPluggedIn(house, "Second", true);
        await house.RunAsync(30);

        // Assert
        Assert.Equal((12, false), (house.Chargers["Second"].Situation.Current, house.Chargers["Second"].Situation.IsPaused));
    }

    [Fact]
    public async Task WhenTheOwnerHasLoweredACarThatIsLeftToHim_ThenTheOtherCarGetsTheRoom()
    {
        // Arrange: the last command was 14 A, which is also the limit of the owner, so nothing has to be given back when he pauses the car.
        await using var house = new ControlledHouse("First", "Second") { Production = 6000m };
        house.SetCable(20m);
        house.Chargers["First"].Situation = house.Chargers["First"].Situation with { Current = 14 };
        SetPluggedIn(house, "Second", false);
        await house.RunAsync(30);
        house.Production = 30_000m;
        await house.RunUntilAsync(() => house.Commands[^1].Command == "14 A");
        await house.RunAsync(10);
        house.Chargers["First"].Situation = house.Chargers["First"].Situation with { IsPaused = true };
        await house.RunUntilAsync(() => house.GetLoad("First").Control == LoadControlState.LeftToOwner);

        // Act
        house.Chargers["First"].Situation = house.Chargers["First"].Situation with { Current = 8, IsPaused = false };
        SetPluggedIn(house, "Second", true);
        await house.RunAsync(60);

        // Assert
        Assert.Equal(20, GetCurrent(house));
    }

    [Theory]
    [InlineData(FlexibleLoadMode.Optimize, 16)]
    [InlineData(FlexibleLoadMode.Optimize, 8)]
    [InlineData(FlexibleLoadMode.Normal, 16)]
    [InlineData(FlexibleLoadMode.Fast, 16)]
    public async Task WhenTheWallboxesKeepTheLimitThemselves_ThenNoCarWaitsForOneThatCannotBeReached(FlexibleLoadMode mode, int current)
    {
        // Arrange
        await using var house = await StartWithOneCarAsync(cable: 16m, current, isEnforcedByDevices: true);
        house.GetLoad("Second").Mode = mode;

        // Act
        SetPluggedIn(house, "Second", true);
        await house.RunAsync(30);
        var second = house.Chargers["Second"].Situation;
        await house.RunAsync(5 * 60);

        // Assert: what is left for it decides the load management.
        Assert.Equal((false, 16), (second.IsPaused, second.Current));
        Assert.Equal(second, house.Chargers["Second"].Situation);
    }

    // With enough sun for both. The second car is away.
    private static async Task<ControlledHouse> StartWithOneCarAsync(decimal cable, int current, bool isEnforcedByDevices = false)
    {
        var house = new ControlledHouse("First", "Second") { Production = 30_000m };
        house.SetCable(cable, isEnforcedByDevices);
        house.Chargers["First"].SerialNumber = "123";
        house.GetLoad("First").MaximumCurrent = current;
        SetPluggedIn(house, "Second", false);
        await house.RunAsync(30);
        Assert.Equal(current, GetCurrent(house));
        house.Chargers["First"].IsReachable = false;
        await house.RunAsync(10);
        return house;
    }

    private static void SetPluggedIn(ControlledHouse house, string name, bool isPluggedIn)
    {
        var charger = house.Chargers[name];
        charger.Situation = charger.Situation with { IsPluggedIn = isPluggedIn, IsPaused = false };
        charger.Poll();
    }

    private static decimal GetCurrent(ControlledHouse house) => house.Chargers.Values.Sum(charger => charger.Situation.Power) / 690m;
}
