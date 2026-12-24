using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing.Control;
using HomeBlaze.Energy.Tests.Testing.Graph;

namespace HomeBlaze.Energy.Tests.Control;

/// <summary>
/// Who gives a saved device back, found by what, and when: a car that is paused at <c>/Car</c>, whose manager, load or path changes while the host is down or
/// the control is off.
/// </summary>
public class SavedDeviceTests
{
    private const string Number = "123";
    private const string GivenBack = "Resume, 13 A";

    [Theory]
    [InlineData(FlexibleLoadMode.Off, false, true)]
    [InlineData(FlexibleLoadMode.Off, true, true)]
    [InlineData(FlexibleLoadMode.Optimize, false, false)]
    public async Task WhenItsLoadIsRemovedOrOfAnotherMode_ThenItIsGivenBackAtOnce(FlexibleLoadMode mode, bool isEnabled, bool isRemoved)
    {
        // Arrange
        await using var house = await StartAsync(mode);

        // Act
        house.Manager.IsEnabled = isEnabled;
        if (isRemoved)
        {
            house.RemoveLoad("Car");
        }

        await house.RunAsync(3);

        // Assert
        AssertIsGivenBack(house);
    }

    [Fact]
    public async Task WhenItsLoadInModeOffIsRemovedWhileTheHostIsDown_ThenItIsGivenBack()
    {
        // Arrange
        await using var house = await StartAsync(FlexibleLoadMode.Off);
        await house.Loop.StopAsync(CancellationToken.None);
        Assert.Equal(string.Empty, house.TakeCommands());

        // Act
        house.RemoveLoad("Car");
        house.Start();
        await house.RunAsync(3);

        // Assert
        AssertIsGivenBack(house);
    }

    [Theory]
    [InlineData(FlexibleLoadMode.Optimize, false, false)]
    [InlineData(FlexibleLoadMode.Optimize, true, false)]
    [InlineData(FlexibleLoadMode.Optimize, false, true)]
    [InlineData(FlexibleLoadMode.Off, false, false)]
    [InlineData(FlexibleLoadMode.Off, true, false)]
    [InlineData(FlexibleLoadMode.Off, false, true)]
    public async Task WhenTheWallboxWasRenamedAndTheControlIsOff_ThenOnlyTheModeOfItsLoadKeepsItOff(
        FlexibleLoadMode mode, bool isPathCorrected, bool isRemoved)
    {
        // Arrange
        await using var house = await StartAsync(mode);

        // Act: the path of the load can still be the old one.
        house.Rename("Car", "Garage");
        house.Start();
        house.Manager.IsEnabled = false;
        if (isPathCorrected)
        {
            house.SetLoad("Car", load => (load.ChargerPath, load.Mode) = ("/Garage", mode));
        }
        else if (isRemoved)
        {
            house.RemoveLoad("Car");
        }

        await house.RunAsync(60);

        // Assert
        if (mode != FlexibleLoadMode.Off || isRemoved)
        {
            AssertIsGivenBack(house);
            return;
        }

        Assert.Equal(string.Empty, house.TakeCommands());
        Assert.Contains("\"/Garage\"", await File.ReadAllTextAsync(house.Data.GetDeviceFiles().Single()), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTheWallboxIsRenamedWhileItIsControlled_ThenItIsGivenBackUntilThePathIsCorrected(bool isCorrectedAtOnce)
    {
        // Arrange
        await using var house = await StartAsync(FlexibleLoadMode.Optimize);

        // Act
        house.Rename("Car", "Garage");
        if (!isCorrectedAtOnce)
        {
            await house.RunAsync(10);
            AssertIsGivenBack(house);
        }

        house.SetLoad("Car", load => load.ChargerPath = "/Garage");
        await house.RunAsync(5);

        // Assert: it is the same wallbox, so nothing waits.
        Assert.Equal(isCorrectedAtOnce ? string.Empty : "6 A", house.TakeCommands().Split(',')[0]);
        Assert.Equal(LoadControlState.Steering, house.Load.Control);
        Assert.DoesNotContain(house.Data.GetDeviceFiles(), file => file.Contains("Car", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenTheWallboxIsNotThereYet_ThenItIsGivenBackWhenItIsLoaded()
    {
        // Arrange
        await using var house = await StartAsync(FlexibleLoadMode.Optimize);
        house.Remove("Car");
        house.Start();
        house.Manager.IsEnabled = false;
        await house.RunAsync(60);
        Assert.Single(house.Data.GetDeviceFiles());

        // Act: at another place.
        house.Host.Add("Garage", house.Charger);
        await house.RunAsync(5);

        // Assert
        AssertIsGivenBack(house);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAnotherWallboxIsAtItsPathNow_ThenItIsFoundByItsNumber(bool isEnabled)
    {
        // Arrange
        await using var house = await StartAsync(FlexibleLoadMode.Optimize);
        var other = AddOther(house, "456");

        // Act: both files are swapped, and the load still has the path.
        house.Rename("Car", "Temporary");
        house.Rename("Other", "Car");
        house.Rename("Temporary", "Other");
        house.Start();
        house.Manager.IsEnabled = isEnabled;
        await house.RunAsync(14);

        // Assert
        Assert.Equal(GivenBack, house.TakeCommands());
        Assert.Empty(other.Commands);
        Assert.Empty(house.Data.GetDeviceFiles());
    }

    [Fact]
    public async Task WhenAMistypedNumberBelongsToAnotherWallbox_ThenThatOneNeverGetsTheChanges()
    {
        // Arrange: the number of the other one answers at the path of the first one.
        await using var house = await StartAsync(FlexibleLoadMode.Optimize);
        house.Charger.Replace("456");
        house.Charger.Poll();
        await house.RunAsync(5);
        var other = AddOther(house, "456");

        // Act: the other one is also added to the manager, and the first one is gone for a while.
        house.Manager.Loads = new Dictionary<string, FlexibleLoadAdapter>(house.Manager.Loads)
        {
            ["Other"] = new ChargerLoad { ChargerPath = "/Other", Mode = FlexibleLoadMode.Normal }
        };
        house.Remove("Car");
        await house.RunAsync(10);

        // Assert
        Assert.Empty(other.Commands);
        Assert.Equal(string.Empty, house.TakeCommands());

        // Act
        house.Manager.IsEnabled = false;
        house.Charger.Replace(Number);
        house.Charger.Poll();
        house.Host.Add("Car", house.Charger);
        await house.RunAsync(5);

        // Assert
        Assert.Equal(GivenBack, house.TakeCommands());
        Assert.Empty(other.Commands);
    }

    [Theory]
    [InlineData(FlexibleLoadMode.Off, EnergyManagerMode.Active, true)]
    [InlineData(FlexibleLoadMode.Off, EnergyManagerMode.Simulation, false)]
    [InlineData(FlexibleLoadMode.Optimize, EnergyManagerMode.Active, false)]
    public async Task WhenItsManagerIsGone_ThenAnotherOneGivesItBackUnlessItIsOffThere(FlexibleLoadMode otherMode, EnergyManagerMode otherManagerMode, bool staysOff)
    {
        // Arrange: the same manager under another name looks like this too.
        await using var house = await StartAsync(FlexibleLoadMode.Off);
        var copy = house.AddCopy();
        copy.Loads["Car"].Mode = otherMode;
        copy.Mode = otherManagerMode;

        // Act
        house.Remove(EnergyTestHost.ManagerName);
        house.Start();
        house.Loop = house.CreateLoop(copy);
        house.OtherLoop = null;
        await house.RunAsync(4);
        Assert.Equal(string.Empty, house.TakeCommands());
        await house.RunAsync(30);

        // Assert
        if (staysOff)
        {
            Assert.Equal(string.Empty, house.TakeCommands());
            Assert.Single(house.Data.GetDeviceFiles());
            return;
        }

        AssertIsGivenBack(house);
    }

    [Fact]
    public async Task WhenANumberIsMistypedWithANewPath_ThenTheOtherChargerIsLeftAlone()
    {
        // Arrange
        await using var house = await StartAsync(FlexibleLoadMode.Optimize);

        // Act: the wait belongs to the numbers and not to the path.
        house.Charger.Replace("456");
        house.Charger.Poll();
        house.Rename("Car", "Garage");
        house.SetLoad("Car", load => load.ChargerPath = "/Garage");
        await house.RunAsync(14);

        // Assert
        Assert.Equal(string.Empty, house.TakeCommands());
        Assert.Contains("the one with the serial number 123 cannot be found", house.Load.ControlMessage, StringComparison.Ordinal);

        // Act
        house.Charger.Replace(Number);
        house.Charger.Poll();
        await house.RunAsync(5);

        // Assert
        Assert.Equal((string.Empty, LoadControlState.Steering), (house.TakeCommands(), house.Load.Control));
    }

    [Fact]
    public async Task WhenANumberIsMistypedAfterTheWallboxWasRenamed_ThenTheOtherChargerIsLeftAlone()
    {
        // Arrange: it is given back at its new path, while the load still has the old one.
        await using var house = await StartAsync(FlexibleLoadMode.Optimize);
        house.Rename("Car", "Garage");
        await house.RunAsync(2);
        Assert.NotEqual(string.Empty, house.TakeCommands());

        // Act
        house.Charger.Replace("456");
        house.Charger.Poll();
        house.SetLoad("Car", load => load.ChargerPath = "/Garage");
        await house.RunAsync(14);

        // Assert
        Assert.Equal(string.Empty, house.TakeCommands());
    }

    [Fact]
    public async Task WhenTheSameNumberIsMistypedBeforeAndAfterARename_ThenTheOtherChargerIsLeftAlone()
    {
        // Arrange
        await using var house = await StartAsync(FlexibleLoadMode.Optimize);
        house.Charger.Replace("456");
        house.Charger.Poll();
        await house.RunAsync(5);
        house.Charger.Replace(Number);
        house.Charger.Poll();
        house.Rename("Car", "Garage");
        await house.RunAsync(3);
        Assert.Equal(GivenBack, house.TakeCommands());

        // Act
        house.Charger.Replace("456");
        house.Charger.Poll();
        house.SetLoad("Car", load => load.ChargerPath = "/Garage");
        await house.RunAsync(14);

        // Assert
        Assert.Equal(string.Empty, house.TakeCommands());
    }

    [Fact]
    public async Task WhenTheNewPathOfAWallboxCannotBeSaved_ThenBothCarsStillGetPower()
    {
        // Arrange
        await using var house = new ControlledHouse("First", "Second");
        foreach (var (name, charger) in house.Chargers)
        {
            charger.SerialNumber = name;
        }

        await house.RunUntilAsync(() => house.Chargers.Values.All(charger => charger.Situation.IsPaused));
        house.TakeCommands();

        // Act
        house.MoveCharger("First", "Garage");
        house.CanSave = false;
        house.Manager.IsEnabled = false;
        await house.RunAsync(5);

        // Assert
        Assert.All(house.Chargers.Values, charger => Assert.False(charger.Situation.IsPaused));

        // Act
        house.CanSave = true;
        await house.RunAsync(5);

        // Assert
        Assert.All(house.Chargers.Values, charger => Assert.Equal((false, 16), (charger.Situation.IsPaused, charger.Situation.Current)));
        Assert.Equal((ControlState.Off, null), (house.Manager.Control, house.Manager.ControlMessage));
    }

    [Fact]
    public async Task WhenTheConfigurationIsReplacedAgainAndAgain_ThenTheDeviceIsAlwaysFound()
    {
        // Arrange: a step of the control runs on another thread.
        await using var house = await StartAsync(FlexibleLoadMode.Optimize);
        using var stop = new CancellationTokenSource();
        var missing = 0;
        var reads = 0;
        var reader = Task.Factory.StartNew(
            () =>
            {
                while (!stop.IsCancellationRequested)
                {
                    missing += house.Manager.Loads["Car"].FindDevice() is null ? 1 : 0;
                    Volatile.Write(ref reads, reads + 1);
                }
            },
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        // Act
        for (var count = 0; count < 2000 || Volatile.Read(ref reads) < 2000; count++)
        {
            house.SetLoad("Car");
        }

        await stop.CancelAsync();
        await reader;

        // Assert
        Assert.Equal(0, missing);
    }

    private static void AssertIsGivenBack(ControlledHouse house)
    {
        Assert.Equal(GivenBack, house.TakeCommands());
        Assert.Equal((false, 13), (house.Charger.Situation.IsPaused, house.Charger.Situation.Current));
    }

    private static SteerableCharger AddOther(ControlledHouse house, string serialNumber)
    {
        var other = new SteerableCharger(house.Host.Time) { SerialNumber = serialNumber };
        other.Poll();
        house.Host.Add("Other", other);
        return other;
    }

    /// <summary>A car that was paused by the manager, and for mode Off also after the control has ended.</summary>
    private static async Task<ControlledHouse> StartAsync(FlexibleLoadMode mode)
    {
        var house = new ControlledHouse();
        house.Charger.SerialNumber = Number;
        house.Charger.Situation = house.Charger.Situation with { Current = 13 };
        house.Charger.Poll();
        await house.RunUntilAsync(() => house.Charger.Situation.IsPaused);
        await house.RunAsync(5);
        if (mode == FlexibleLoadMode.Off)
        {
            house.Load.Mode = mode;
            await house.RunAsync(2);
            house.Manager.IsEnabled = false;
            await house.RunAsync(5);
            Assert.Equal(LoadControlState.KeptOff, house.Load.Control);
        }

        house.TakeCommands();
        return house;
    }
}
