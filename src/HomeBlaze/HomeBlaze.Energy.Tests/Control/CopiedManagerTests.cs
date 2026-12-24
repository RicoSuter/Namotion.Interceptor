using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing.Control;
using HomeBlaze.Energy.Tests.Testing.Graph;

namespace HomeBlaze.Energy.Tests.Control;

/// <summary>A manager next to a copy of it, for example because its configuration file was copied to try other settings.</summary>
public class CopiedManagerTests
{
    public static TheoryData<bool, FlexibleLoadMode> Orders()
    {
        var data = new TheoryData<bool, FlexibleLoadMode>();
        foreach (var mode in new[] { FlexibleLoadMode.Off, FlexibleLoadMode.Optimize })
        {
            data.Add(false, mode);
            data.Add(true, mode);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Orders))]
    public async Task WhenACopyOnlySimulates_ThenAllCommandsOfDaysAreThoseWithoutIt(bool isCopyFirst, FlexibleLoadMode mode)
    {
        // Arrange
        await using var alone = new ControlledHouse { IsOtherFirst = isCopyFirst };
        await using var house = new ControlledHouse { IsOtherFirst = isCopyFirst };
        house.AddCopy();

        // Act
        await RunDaysAsync(alone, mode);
        await RunDaysAsync(house, mode);

        // Assert
        Assert.InRange(alone.Commands.Count, 8, 500);
        Assert.Equal(alone.Commands, house.Commands);
        Assert.Equal((ControlState.Off, null), (house.OtherManager!.Control, house.OtherManager.ControlMessage));
        Assert.All(house.OtherManager.Loads.Values, load => Assert.Equal(LoadControlState.NotControlled, load.Control));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenADisabledManagerKeepsACarOff_ThenACopyInAnotherModeLeavesItOff(bool isCopyFirst)
    {
        // Arrange: the copy starts with the next start of the host.
        await using var house = await HandBackTests.StartWithPausedCarAsync();
        house.IsOtherFirst = isCopyFirst;
        house.Load.Mode = FlexibleLoadMode.Off;
        await house.RunAsync(2);
        house.Manager.IsEnabled = false;
        house.AddCopy().Loads["Car"].Mode = FlexibleLoadMode.Optimize;

        // Act
        house.Start();
        await house.RunAsync(60);
        house.OtherManager!.Mode = EnergyManagerMode.Active;
        await house.RunAsync(60);
        house.OtherManager.Site.GridMeters = [];
        (house.OtherManager.Mode, house.OtherManager.IsEnabled) = (EnergyManagerMode.Simulation, true);
        await house.RunAsync(60);

        // Assert
        Assert.Equal(string.Empty, house.TakeCommands());
        Assert.True(house.Charger.Situation.IsPaused);
        Assert.Equal(LoadControlState.KeptOff, house.Load.Control);
        Assert.Single(house.Data.GetDeviceFiles());

        // Act: the mode of the manager that has steered it still counts.
        house.Load.Mode = FlexibleLoadMode.Normal;
        await house.RunAsync(5);

        // Assert
        Assert.Equal("Resume, 13 A", house.TakeCommands());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTheOriginalIsRemoved_ThenTheCopyGivesTheDeviceBackAfterSomeMinutes(bool isCopyFirst)
    {
        // Arrange: the host was killed, and the file of the original is gone at the next start.
        await using var house = await HandBackTests.StartWithPausedCarAsync();
        house.IsOtherFirst = isCopyFirst;
        house.AddCopy();
        house.Start();
        house.Loop = house.CreateLoop(house.OtherManager!);
        house.OtherLoop = null;
        await house.RunAsync(20);
        Assert.Equal(string.Empty, house.TakeCommands());

        // Act
        house.Remove(EnergyTestHost.ManagerName);
        await house.RunAsync(4);

        // Assert: it can come back, for example while its file is replaced.
        Assert.Equal(string.Empty, house.TakeCommands());
        await house.RunAsync(10);
        Assert.Equal("Resume, 13 A", house.TakeCommands());
        Assert.Empty(house.Data.GetDeviceFiles());
    }

    [Fact]
    public async Task WhenTheManagerIsRenamed_ThenItStillGivesTheDeviceBack()
    {
        // Arrange: off at the next start, which does not know that it was the same one.
        await using var house = await HandBackTests.StartWithPausedCarAsync();
        house.Rename(EnergyTestHost.ManagerName, "Renamed");
        house.Start();
        house.Manager.IsEnabled = false;

        // Act
        await house.RunAsync(15);

        // Assert
        Assert.Equal("Resume, 13 A", house.TakeCommands());
        Assert.Empty(house.Data.GetDeviceFiles());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenBothAreActive_ThenOnlyOneOfThemSendsCommands(bool isCopyFirst)
    {
        // Arrange
        await using var house = new ControlledHouse { IsOtherFirst = isCopyFirst };
        var copy = house.AddCopy();
        (copy.Mode, copy.IsEnabled) = (EnergyManagerMode.Active, true);

        // Act
        await house.RunAsync(60);

        // Assert
        Assert.Equal("6 A, Pause", house.TakeCommands());
        Assert.Equal(
            isCopyFirst ? (ControlState.Error, ControlState.Active) : (ControlState.Active, ControlState.Error), (house.Manager.Control, copy.Control));

        // Act: the one that controls nothing is switched off, and the other one then.
        var (first, second) = isCopyFirst ? (house.Manager, copy) : (copy, house.Manager);
        first.IsEnabled = false;
        await house.RunAsync(20);
        Assert.Equal(string.Empty, house.TakeCommands());
        second.IsEnabled = false;
        await house.RunAsync(20);

        // Assert
        Assert.Equal("Resume, 16 A", house.TakeCommands());
        Assert.Empty(house.Data.GetDeviceFiles());
    }

    // Everything that can end or interrupt the control, at the same times in each run. Every third hour, all is well again.
    private static async Task RunDaysAsync(ControlledHouse house, FlexibleLoadMode mode)
    {
        var random = new Random(1);
        for (var hour = 0; hour < 18; hour++)
        {
            house.Production = random.Next(0, 12_000);
            if (hour % 3 == 0)
            {
                (house.Manager.IsEnabled, house.Manager.Mode, house.IsGridReachable) = (true, EnergyManagerMode.Active, true);
                house.Load.Mode = FlexibleLoadMode.Optimize;
                house.Charger.Situation = house.Charger.Situation with { IsPluggedIn = true, IsOffline = false, Status = VehicleChargerControlStatus.Available };
            }
            else
            {
                house.Load.Mode = mode;
                await DisturbAsync(house, random.Next(8));
            }

            await house.RunAsync(60);
        }
    }

    private static async Task DisturbAsync(ControlledHouse house, int kind)
    {
        switch (kind)
        {
            case 0:
                house.Manager.IsEnabled = false;
                break;
            case 1:
                house.Manager.Mode = EnergyManagerMode.Simulation;
                break;
            case 2:
                await house.RestartAsync();
                break;
            case 3:
                house.Start();
                break;
            case 4:
                house.IsGridReachable = false;
                break;
            case 5:
                house.Charger.Situation = house.Charger.Situation with { IsPluggedIn = false, IsPaused = false };
                break;
            case 6:
                house.Charger.Situation = house.Charger.Situation with { IsOffline = true };
                break;
            default:
                house.Charger.Situation = house.Charger.Situation with { Status = VehicleChargerControlStatus.Locked };
                break;
        }
    }
}
