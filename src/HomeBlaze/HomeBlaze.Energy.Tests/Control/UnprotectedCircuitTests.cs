using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Control;
using HomeBlaze.Energy.Control.Notices;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing.Control;

namespace HomeBlaze.Energy.Tests.Control;

/// <summary>What the manager says about a cable that only it protects while it does not control the wallboxes on it.</summary>
public class UnprotectedCircuitTests
{
    // 32 A and 20 A on three phases.
    private static readonly string Warning = ControlTexts.CircuitUnprotected("Cable", 22080m, 13800m, ControlState.Off);

    [Theory]
    [InlineData("disabled")]
    [InlineData("stopped")]
    public async Task WhenTheControlEnds_ThenTheManagerSaysThatNothingProtectsTheCable(string end)
    {
        // Arrange: both share the cable.
        await using var house = await StartAsync(16, 16);
        Assert.Null(house.Manager.ControlMessage);

        // Act
        switch (end)
        {
            case "disabled":
                house.Manager.IsEnabled = false;
                break;
            case "stopped":
                await house.Loop.StopAsync(CancellationToken.None);
                house.IsRunning = false;
                break;
        }

        // Assert: from the first step on, with the limits that the wallboxes get back.
        await house.StepAsync();
        Assert.Equal(Warning, house.Manager.ControlMessage);
        await house.RunAsync(15);
        Assert.Equal(Warning, house.Manager.ControlMessage);
        Assert.Equal(32m, house.Chargers.Values.Sum(charger => charger.Situation.Current));
    }

    [Fact]
    public async Task WhenTheManagerOnlySimulates_ThenThereIsNoWarning()
    {
        // Arrange
        await using var house = await StartAsync(16, 16);

        // Act
        house.Manager.Mode = EnergyManagerMode.Simulation;
        await house.RunAsync(15);

        // Assert
        Assert.Equal((ControlState.Off, null), (house.Manager.Control, house.Manager.ControlMessage));
        Assert.True(house.Loop.IsIdle);
    }

    [Fact]
    public async Task WhenTheManagerIsOnAgain_ThenTheWarningEnds()
    {
        // Arrange
        await using var house = await StartAsync(16, 16);
        house.Manager.IsEnabled = false;
        await house.RunAsync(15);

        // Act
        house.Manager.IsEnabled = true;
        await house.RunAsync(5);

        // Assert
        Assert.Equal((ControlState.Active, null), (house.Manager.Control, house.Manager.ControlMessage));
    }

    [Fact]
    public async Task WhenTheConfigurationIsInvalid_ThenTheWarningFollowsTheError()
    {
        // Arrange
        await using var house = await StartAsync(16, 16);

        // Act
        house.Manager.Site.GridMeters = [];
        await house.RunAsync(1);

        // Assert
        Assert.Equal(ControlState.Error, house.Manager.Control);
        Assert.EndsWith(ControlTexts.CircuitUnprotected("Cable", 22080m, 13800m, ControlState.Error), house.Manager.ControlMessage, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(10, 10, false)]
    [InlineData(10, 11, true)]
    public async Task WhenTheLimitsOfTheWallboxesFitTheCable_ThenThereIsNoWarning(int first, int second, bool isWarned)
    {
        // Arrange: the maximum current of a load only applies while the manager controls it.
        await using var house = await StartAsync(first, second);
        house.GetLoad("First").MaximumCurrent = 16m;
        await house.RunAsync(5);

        // Act
        house.Manager.IsEnabled = false;
        await house.RunAsync(15);

        // Assert
        Assert.Equal(isWarned, house.Manager.ControlMessage is not null);
    }

    [Fact]
    public async Task WhenTheDevicesKeepTheLimit_ThenThereIsNoWarning()
    {
        // Arrange
        await using var house = await StartAsync(16, 16, isEnforcedByDevices: true);

        // Act
        house.Manager.IsEnabled = false;
        await house.RunAsync(15);

        // Assert
        Assert.Null(house.Manager.ControlMessage);
    }

    [Fact]
    public async Task WhenAWallboxStaysOff_ThenItDoesNotCount()
    {
        // Arrange
        await using var house = await StartAsync(16, 16);
        house.GetLoad("First").Mode = FlexibleLoadMode.Off;
        await house.RunAsync(10);
        Assert.True(house.Chargers["First"].Situation.IsPaused);

        // Act
        house.Manager.IsEnabled = false;
        await house.RunAsync(15);

        // Assert
        Assert.Equal(LoadControlState.KeptOff, house.GetLoad("First").Control);
        Assert.Null(house.Manager.ControlMessage);
    }

    [Fact]
    public async Task WhenOneWallboxCannotBeControlled_ThenOnlyItsLimitCounts()
    {
        // Arrange
        await using var house = await StartAsync(16, 16);

        // Act
        Block(house, "First");
        await house.RunAsync(10);

        // Assert: the manager keeps the other one within the rest.
        Assert.Null(house.Manager.ControlMessage);

        // Act
        Block(house, "Second");
        await house.RunAsync(10);

        // Assert
        Assert.Equal(
            (ControlState.Active, ControlTexts.CircuitUnprotected("Cable", 22080m, 13800m, ControlState.Active)),
            (house.Manager.Control, house.Manager.ControlMessage));

        // Act: without a car, nothing is drawn.
        house.Chargers["Second"].Situation = house.Chargers["Second"].Situation with { IsPluggedIn = false };
        await house.RunAsync(2);

        // Assert
        Assert.Null(house.Manager.ControlMessage);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenTheOwnerHasPausedACar_ThenItOnlyCountsAfterHeHasResumedIt(bool isResumed)
    {
        // Arrange: the manager leaves it to him, and cannot control the other one.
        await using var house = await StartAsync(16, 16);
        house.Chargers["First"].Situation = house.Chargers["First"].Situation with { IsPaused = true };
        await house.RunUntilAsync(() => house.GetLoad("First").Control == LoadControlState.LeftToOwner);
        Block(house, "Second");
        await house.RunAsync(10);
        Assert.Null(house.Manager.ControlMessage);

        // Act
        house.Chargers["First"].Situation = house.Chargers["First"].Situation with { IsPaused = !isResumed };
        await house.RunAsync(10);

        // Assert
        Assert.Equal(LoadControlState.LeftToOwner, house.GetLoad("First").Control);
        Assert.Equal(isResumed ? ControlTexts.CircuitUnprotected("Cable", 22080m, 13800m, ControlState.Active) : null, house.Manager.ControlMessage);
    }

    [Fact]
    public async Task WhenOneWallboxAloneIsTooMuch_ThenTheWarningIsAboutThisOne()
    {
        // Arrange
        await using var house = new ControlledHouse { Production = 20_000m };
        house.SetCable(10m);
        await house.RunAsync(20);

        // Act
        house.Manager.IsEnabled = false;
        await house.RunAsync(15);

        // Assert
        Assert.Equal(ControlTexts.CircuitUnprotected("Cable", 11040m, 6900m, ControlState.Off), house.Manager.ControlMessage);
    }

    [Theory]
    [InlineData(3, 25_000, false)]
    [InlineData(3, 20_000, true)]
    [InlineData(1, 20_000, false)]
    public async Task WhenTheCableHasAMaximumPower_ThenThePowerCounts(int phases, int maximumPower, bool isWarned)
    {
        // Arrange: below a cable whose limit fits.
        await using var house = new ControlledHouse("First", "Second");
        foreach (var charger in house.Chargers.Values)
        {
            charger.ChargingPhases = phases;
        }

        house.SetCable(32m);
        house.Manager.Circuits = new Dictionary<string, CircuitConfiguration>
        {
            ["Main"] = new() { MaximumPower = maximumPower }, ["Cable"] = new() { MaximumCurrent = 32m, Parent = "Main" }
        };

        // Act
        house.Manager.IsEnabled = false;
        await house.StepAsync();

        // Assert
        Assert.Equal(isWarned ? ControlTexts.CircuitUnprotected("Main", 22080m, maximumPower, ControlState.Off) : null, house.Manager.ControlMessage);
    }

    [Theory]
    [InlineData(20, false)]
    [InlineData(19, true)]
    public async Task WhenTheDevicesKeepTheLimitOfASmallerCable_ThenNoMoreThanThatCounts(int mainCurrent, bool isWarned)
    {
        // Arrange
        await using var house = new ControlledHouse("First", "Second");
        house.SetCable(20m, isEnforcedByDevices: true);
        house.Manager.Circuits = new Dictionary<string, CircuitConfiguration>(house.Manager.Circuits) { ["Main"] = new() { MaximumCurrent = mainCurrent } };
        house.Manager.Circuits["Cable"].Parent = "Main";

        // Act
        house.Manager.IsEnabled = false;
        await house.StepAsync();

        // Assert
        Assert.Equal(isWarned, house.Manager.ControlMessage?.Contains(ControlTexts.CircuitUnprotected("Main", 13800m, mainCurrent * 690m, ControlState.Off), StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task WhenTheCircuitsFormACycle_ThenOnlyTheErrorShows()
    {
        // Arrange
        await using var house = await StartAsync(16, 16);

        // Act
        house.Manager.Circuits["Cable"].Parent = "Cable";
        await house.StepAsync();

        // Assert
        Assert.Equal(ControlState.Error, house.Manager.Control);
        Assert.Contains("its own parent", house.Manager.ControlMessage, StringComparison.Ordinal);
    }

    private static void Block(ControlledHouse house, string name) =>
        house.Chargers[name].Situation = house.Chargers[name].Situation with { Status = VehicleChargerControlStatus.SelfControlled };

    private static async Task<ControlledHouse> StartAsync(int first, int second, bool isEnforcedByDevices = false)
    {
        var house = new ControlledHouse("First", "Second") { Production = 20_000m };
        foreach (var (name, current) in new[] { ("First", first), ("Second", second) })
        {
            house.Chargers[name].Situation = house.Chargers[name].Situation with { Current = current };
            house.Chargers[name].Poll();
        }

        house.SetCable(20m, isEnforcedByDevices);
        await house.RunAsync(30);
        Assert.All(house.Manager.Loads.Values, load => Assert.Equal(LoadControlState.Steering, load.Control));
        return house;
    }
}
