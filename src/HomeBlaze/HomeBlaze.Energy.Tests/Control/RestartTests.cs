using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing.Control;
using HomeBlaze.Energy.Tests.Testing.Graph;

namespace HomeBlaze.Energy.Tests.Control;

/// <summary>What a new start does with what the last one has left.</summary>
public class RestartTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenTheHostWasKilled_ThenTheNextStartContinuesOrGivesBack(bool isStillControlled)
    {
        // Arrange
        await using var house = await HandBackTests.StartWithPausedCarAsync();

        // Act
        house.Start();
        house.Manager.IsEnabled = isStillControlled;
        await house.RunAsync(20);

        // Assert
        Assert.Equal(isStillControlled ? string.Empty : "Resume, 13 A", house.TakeCommands());
        Assert.Equal(isStillControlled ? LoadControlState.Steering : LoadControlState.NotControlled, house.Load.Control);
        Assert.Equal(isStillControlled, house.Charger.Situation.IsPaused);
    }

    [Fact]
    public async Task WhenAChargerAnswersSomeStepsAfterTheStart_ThenItsCarStaysPaused()
    {
        // Arrange: only one of them is polled in the first step.
        await using var house = new ControlledHouse("First", "Second", "Third");
        await house.RunUntilAsync(() => house.Chargers.Values.All(charger => charger.Situation.IsPaused));
        await house.RunAsync(5);
        house.TakeCommands();

        // Act
        house.Start();
        await house.RunAsync(20);

        // Assert
        Assert.Equal(string.Empty, house.TakeCommands());
        Assert.All(house.Manager.Loads.Values, load => Assert.Equal(LoadControlState.Steering, load.Control));
    }

    /// <summary>The commands from the start to the hand back, each with the moment before and after it was sent.</summary>
    public static TheoryData<int, bool> Crashes()
    {
        var data = new TheoryData<int, bool>();
        for (var command = 0; command < 6; command++)
        {
            data.Add(command, false);
            data.Add(command, true);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Crashes))]
    public async Task WhenTheHostIsKilledAtAnyCommand_ThenTheChargerIsStillGivenBack(int command, bool isAfterSending)
    {
        // Arrange: 6 A, pause, resume, 10 A, 6 A and 13 A.
        await using var house = new ControlledHouse();
        house.Charger.Situation = house.Charger.Situation with { Current = 13 };
        house.Charger.Poll();
        IReadOnlyDictionary<string, byte[]>? files = null;
        var count = 0;
        house.Charger.Respond = _ =>
        {
            if (count++ == command)
            {
                files = house.Data.TakeSnapshot();
                return isAfterSending ? CommandResult.Accepted : CommandResult.Failed;
            }

            return CommandResult.Accepted;
        };
        house.Stepped = () =>
        {
            house.Production = house.Now.TimeOfDay.TotalMinutes is > 30 and < 60 ? 7500m : 0m;
            house.Manager.IsEnabled = house.Now.TimeOfDay.TotalMinutes < 62;
        };

        // Act
        await house.RunUntilAsync(() => files is not null, 120);
        house.Data.Restore(files!);
        house.Stepped = null;
        house.Production = 0m;
        house.Start();
        house.Manager.IsEnabled = false;
        await house.RunAsync(15);

        // Assert
        Assert.Equal((false, 13), (house.Charger.Situation.IsPaused, house.Charger.Situation.Current));
        Assert.Empty(house.Data.GetDeviceFiles());
    }

    [Theory]
    [InlineData("cut off", 6)]
    [InlineData("empty", 6)]
    [InlineData("only the temporary file", 13)]
    [InlineData("only a cut off temporary file", 6)]
    public async Task WhenTheHostCrashesWhileWritingTheFile_ThenTheCarDoesNotStayPaused(string damage, int expectedCurrent)
    {
        // Arrange
        await using var house = await HandBackTests.StartWithPausedCarAsync();
        var file = house.Data.GetDeviceFiles().Single();
        var content = await File.ReadAllBytesAsync(file);
        switch (damage)
        {
            case "cut off":
                await File.WriteAllBytesAsync(file, content[..(content.Length / 2)]);
                break;
            case "empty":
                await File.WriteAllBytesAsync(file, []);
                break;
            case "only the temporary file":
                File.Move(file, $"{file}.{Guid.NewGuid():N}.tmp");
                break;
            case "only a cut off temporary file":
                File.Delete(file);
                await File.WriteAllBytesAsync($"{file}.{Guid.NewGuid():N}.tmp", content[..(content.Length / 2)]);
                break;
        }

        // Act: with a load that has no entry anymore, so that only the name of the file tells the device.
        house.Start();
        house.RemoveLoad("Car");
        await house.RunAsync(20);

        // Assert: with damaged changes, the limit stays.
        Assert.Equal((false, expectedCurrent), (house.Charger.Situation.IsPaused, house.Charger.Situation.Current));
        Assert.Empty(house.Data.GetDeviceFiles());
    }

    [Fact]
    public async Task WhenTheFileIsDamagedAndTheManagerIsStillActive_ThenItSaysSoAndGoesOn()
    {
        // Arrange
        await using var house = await HandBackTests.StartWithPausedCarAsync();
        await File.WriteAllBytesAsync(house.Data.GetDeviceFiles().Single(), []);

        // Act
        house.Start();
        house.Production = 7500m;
        await house.RunAsync(1);

        // Assert
        Assert.Contains("damaged", house.Load.ControlMessage, StringComparison.Ordinal);
        await house.RunUntilAsync(() => house.Charger.Situation is { IsPaused: false, Current: 6 });
    }

    [Theory]
    [InlineData(true, 13)]
    [InlineData(false, 6)]
    public async Task WhenTheChargerWasRenamedMeanwhile_ThenItIsStillGivenBack(bool hasSerialNumber, int expectedCurrent)
    {
        // Arrange
        await using var house = new ControlledHouse();
        house.Charger.Situation = house.Charger.Situation with { Current = 13 };
        house.Charger.SerialNumber = hasSerialNumber ? "123" : null;
        house.Charger.Poll();
        await house.RunUntilAsync(() => house.Charger.Situation.IsPaused);
        house.Host.Root.Children = house.Host.Root.Children.Where(child => child.Key != "Car").ToDictionary();
        house.Host.Add("Garage", house.Charger);

        // Act
        house.Start();
        house.SetLoad("Car", load => (load.ChargerPath, load.Mode) = ("/Garage", FlexibleLoadMode.Normal));
        await house.RunAsync(20);

        // Assert: without a serial number, it could be another charger with another limit.
        Assert.Equal((false, expectedCurrent), (house.Charger.Situation.IsPaused, house.Charger.Situation.Current));
        Assert.DoesNotContain(house.Data.GetDeviceFiles(), file => file.Contains("Garage", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenAnotherChargerIsAtThePath_ThenItIsLeftAloneAndTheChangesOfTheFirstOneAreKept()
    {
        // Arrange
        await using var house = new ControlledHouse();
        house.Charger.SerialNumber = "123";
        house.Charger.Poll();
        await house.RunUntilAsync(() => house.Charger.Situation.IsPaused);
        var other = new SteerableCharger(house.Host.Time) { SerialNumber = "456" };
        other.Situation = other.Situation with { IsPaused = true, Current = 8 };
        other.Poll();
        house.Host.Add("Car", other);

        // Act
        house.Start();
        house.Manager.IsEnabled = false;
        await house.RunAsync(20);

        // Assert
        Assert.Empty(other.Commands);
        Assert.Single(house.Data.GetDeviceFiles());
        Assert.Equal(LoadControlState.NotControlled, house.Load.Control);
    }

    [Fact]
    public async Task WhenTheDeviceIsLoadedLater_ThenItIsGivenBackThen()
    {
        // Arrange
        await using var house = await HandBackTests.StartWithPausedCarAsync();
        var children = house.Host.Root.Children;
        house.Host.Root.Children = children.Where(child => child.Key != "Car").ToDictionary();
        house.Start();
        house.Manager.IsEnabled = false;
        await house.RunAsync(30);

        // Act
        house.Host.Root.Children = children;
        await house.RunAsync(15);

        // Assert
        Assert.Equal("Resume, 13 A", house.TakeCommands());
        Assert.Empty(house.Data.GetDeviceFiles());
    }
}
