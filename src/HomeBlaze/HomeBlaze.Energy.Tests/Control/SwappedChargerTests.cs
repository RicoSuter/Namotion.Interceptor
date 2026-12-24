using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Control.Notices;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing.Control;
using HomeBlaze.Energy.Tests.Testing.Graph;
using System.Globalization;
using Microsoft.Extensions.Logging;

namespace HomeBlaze.Energy.Tests.Control;

/// <summary>
/// What is saved belongs to a wallbox and not to its path: two paused cars whose wallboxes get the name of each other, and wallboxes that are there twice.
/// </summary>
public class SwappedChargerTests
{
    public static TheoryData<bool, bool, string> Swaps()
    {
        var data = new TheoryData<bool, bool, string>();
        foreach (var end in new[] { "disabled", "simulation", "normal", "removed", "active" })
        {
            foreach (var isHostDown in new[] { false, true })
            {
                data.Add(isHostDown, false, end);
                data.Add(isHostDown, true, end);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Swaps))]
    public async Task WhenTwoWallboxesSwapTheirNames_ThenEachCarGetsItsOwnLimitBack(bool isHostDown, bool doLoadsFollow, string end)
    {
        // Arrange
        await using var house = await StartWithPausedCarsAsync();

        // Act
        house.SwapChargers("Left", "Right");
        if (doLoadsFollow)
        {
            house.SetLoads("Left", "Right");
        }

        if (isHostDown)
        {
            house.Start();
        }

        await EndAsync(house, end);
        await house.RunAsync(20);

        // Assert: with the control still on, nothing happens, because each one is still the same wallbox.
        if (end == "active")
        {
            Assert.Equal(string.Empty, house.TakeCommands());
            house.Manager.IsEnabled = false;
            await house.RunAsync(5);
        }

        Assert.Equal([(false, 13), (false, 9)], house.Chargers.Values.Select(charger => (charger.Situation.IsPaused, charger.Situation.Current)));
        Assert.Empty(house.Data.GetDeviceFiles());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAWallboxGetsTheNameOfAnotherSteeredOne_ThenBothAreGivenBack(bool isEnabled)
    {
        // Arrange: the second one was removed before, and the first one gets its path.
        await using var house = await StartWithPausedCarsAsync();
        house.Remove("Right");

        // Act
        house.MoveCharger("Left", "Right");
        house.Start();
        house.Manager.IsEnabled = isEnabled;
        house.RemoveLoad("Left");
        house.GetLoad("Right").Mode = FlexibleLoadMode.Normal;
        await house.RunAsync(20);

        // Assert
        Assert.Equal((false, 13), (house.Chargers["Left"].Situation.IsPaused, house.Chargers["Left"].Situation.Current));

        // Act: the other one is back under another name.
        house.Host.Add("Garage", house.Chargers["Right"]);
        await house.RunAsync(5);

        // Assert
        Assert.Equal((false, 9), (house.Chargers["Right"].Situation.IsPaused, house.Chargers["Right"].Situation.Current));
        Assert.Empty(house.Data.GetDeviceFiles());
    }

    [Fact]
    public async Task WhenTwoEntriesHaveTheSameNumber_ThenOneSteersAndTheOtherOneSaysWhyNot()
    {
        // Arrange: the second entry is the same wallbox again.
        await using var house = new ControlledHouse("Car", "Second");
        house.Chargers["Car"].SerialNumber = house.Chargers["Second"].SerialNumber = "123";

        // Act
        await house.RunAsync(30);

        // Assert
        Assert.Equal("6 A, Pause", house.TakeCommands());
        Assert.Equal(ControlState.Active, house.Manager.Control);
        Assert.Equal((LoadControlState.Steering, LoadControlState.NotControlled), (house.GetLoad("Car").Control, house.GetLoad("Second").Control));
        Assert.StartsWith(ControlTexts.SameDevice("Car"), house.GetLoad("Second").ControlMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheMistypedNumberIsTheOneOfAnotherOwnWallbox_ThenThatOneIsStillSteeredByItsLoad()
    {
        // Arrange
        await using var house = await StartWithPausedCarsAsync();

        // Act: the load of the first one is the first in the configuration.
        house.Chargers["Left"].Replace("Right");
        house.Chargers["Left"].Poll();
        await house.RunAsync(14);

        // Assert
        Assert.Equal(string.Empty, house.TakeCommands());
        Assert.Equal((LoadControlState.NotControlled, LoadControlState.Steering), (house.GetLoad("Left").Control, house.GetLoad("Right").Control));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTheNumberGetsKnownLater_ThenTheChangesStillBelongToTheWallbox(bool isHostDown)
    {
        // Arrange: the state is saved by path first.
        await using var house = new ControlledHouse();
        await house.RunUntilAsync(() => house.Charger.Situation.IsPaused);
        await house.RunAsync(5);
        Assert.EndsWith("%2FCar.json", house.Data.GetDeviceFiles().Single(), StringComparison.Ordinal);
        house.TakeCommands();

        // Act
        house.Charger.SerialNumber = "123";
        if (isHostDown)
        {
            house.Start();
        }

        await house.RunAsync(5);

        // Assert: then by number.
        Assert.Equal(string.Empty, house.TakeCommands());
        Assert.EndsWith("SteerableCharger%3A123.json", house.Data.GetDeviceFiles().Single(), StringComparison.Ordinal);

        // Act: at the next start, it has not reported it yet.
        house.Charger.SerialNumber = null;
        house.Start();
        await house.RunAsync(5);
        Assert.Equal(string.Empty, house.TakeCommands());
        house.Manager.IsEnabled = false;
        await house.RunAsync(5);

        // Assert
        Assert.Equal("Resume, 16 A", house.TakeCommands());
        Assert.Empty(house.Data.GetDeviceFiles());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenACarStaysOffAfterARename_ThenItsLoadStillSaysSo(bool isManagerRenamed)
    {
        // Arrange
        await using var house = await StartWithPausedCarsAsync();
        house.GetLoad("Left").Mode = FlexibleLoadMode.Off;
        await house.RunAsync(2);
        house.Manager.IsEnabled = false;
        await house.RunAsync(5);

        // Act: the load still has the old path of the wallbox.
        if (isManagerRenamed)
        {
            house.Rename(EnergyTestHost.ManagerName, "Renamed");
        }
        else
        {
            house.MoveCharger("Left", "Garage");
        }

        house.Start();
        house.TakeCommands();

        // Assert: at any time.
        house.Stepped = () =>
        {
            Assert.Equal((LoadControlState.KeptOff, 0m), (house.GetLoad("Left").Control, house.GetLoad("Left").RequestedPower));
            Assert.StartsWith(ControlTexts.KeptOff, house.GetLoad("Left").ControlMessage, StringComparison.Ordinal);
        };
        await house.RunAsync(20);
        Assert.True(house.Chargers["Left"].Situation.IsPaused);
    }

    [Fact]
    public async Task WhenAWallboxIsAddedWhileAnotherOneIsMissing_ThenItSaysWhyItWaits()
    {
        // Arrange
        await using var house = await StartWithPausedCarsAsync();
        house.RemoveLoad("Left");
        await house.RunAsync(5);
        house.Remove("Left");

        // Act
        var added = new SteerableCharger(house.Host.Time) { SerialNumber = "New" };
        added.Poll();
        house.Host.Add("Added", added);
        house.SetLoad("Left", load => load.ChargerPath = "/Added");
        var until = house.Now.AddSeconds(30).AddMinutes(15);
        await house.RunAsync(5);

        // Assert
        Assert.Equal(
            $"This wallbox is new, and the one with the serial number Left cannot be found. If its number is mistyped, correct it. The energy manager controls it from {until:HH:mm} on.",
            house.GetLoad("Left").ControlMessage);

        // Act: the missing one is there again.
        house.Host.Add("Left", house.Chargers["Left"]);
        house.Stepped = () => added.Poll();
        await house.RunAsync(1);

        // Assert
        Assert.Null(house.GetLoad("Left").ControlMessage);
        await house.RunUntilAsync(() => house.GetLoad("Left").Control == LoadControlState.Steering, 3);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenAWallboxOfAnotherMakerHasTheSameNumber_ThenItNeverGetsTheSettingsOfTheMissingOne(bool isEnabled)
    {
        // Arrange: the saved ones are of another type.
        await using var house = await StartWithPausedCarsAsync();
        house.Data.Rename(typeof(SteerableCharger).FullName!, typeof(PolledCharger).FullName!);
        var files = house.Data.GetDeviceFiles().Order().ToArray();

        // Act
        house.Start();
        house.Manager.IsEnabled = isEnabled;
        await house.RunAsync(20);
        house.Manager.IsEnabled = false;
        await house.RunAsync(20);

        // Assert
        Assert.Equal(string.Empty, house.TakeCommands());
        Assert.Equal(files, house.Data.GetDeviceFiles().Order());
    }

    [Fact]
    public async Task WhenANumberIsReportedLateAtANewPath_ThenOneFileIsLeft()
    {
        // Arrange
        await using var house = await StartWithPausedCarsAsync();
        house.MoveCharger("Left", "Garage");
        house.SetLoads("Left");
        house.Chargers["Left"].SerialNumber = null;
        house.Start();
        await house.RunAsync(10);
        house.TakeCommands();

        // Act
        house.Chargers["Left"].SerialNumber = "Left";
        await house.RunAsync(30);

        // Assert
        Assert.InRange(house.Commands.Count, 0, 2);
        Assert.Equal(2, house.Data.GetDeviceFiles().Count());
        Assert.True(house.Chargers["Left"].Situation.IsPaused);
        house.Manager.IsEnabled = false;
        await house.RunAsync(5);
        Assert.Equal((false, 13), (house.Chargers["Left"].Situation.IsPaused, house.Chargers["Left"].Situation.Current));
        Assert.Empty(house.Data.GetDeviceFiles());
    }

    [Fact]
    public async Task WhenACarIsPausedWhileItsNumberIsNotReported_ThenItGetsPowerAndTheLimitOfItsOwnerBack()
    {
        // Arrange: only a lower limit is saved with the number.
        await using var house = new ControlledHouse("Left") { Production = 6000m };
        house.Charger.SerialNumber = "Left";
        house.Charger.Situation = house.Charger.Situation with { Current = 13 };
        house.Charger.Poll();
        await house.RunUntilAsync(() => house.Charger.Situation.Current == 8);
        await house.RunAsync(10);
        house.MoveCharger("Left", "Garage");
        house.SetLoads("Left");
        house.Charger.SerialNumber = null;
        house.Start();
        house.Production = 0m;
        await house.RunUntilAsync(() => house.Charger.Situation.IsPaused);
        await house.RunAsync(10);

        // Act
        house.Charger.SerialNumber = "Left";
        await house.RunAsync(5);

        // Assert
        Assert.Equal(LoadControlState.Steering, house.Load.Control);
        Assert.Single(house.Data.GetDeviceFiles());
        house.Manager.IsEnabled = false;
        await house.RunAsync(5);
        Assert.Equal((false, 13), (house.Charger.Situation.IsPaused, house.Charger.Situation.Current));
        Assert.Empty(house.Data.GetDeviceFiles());
    }

    [Fact]
    public async Task WhenANewWallboxGetsThePathOfAnotherOneWhileNothingCanBeSaved_ThenTheControlGoesOn()
    {
        // Arrange
        await using var house = await StartWithPausedCarsAsync();
        house.CanSave = false;

        // Act: the new path of the first one cannot be saved, and the new one needs no file yet.
        house.MoveCharger("Left", "Garage");
        house.SetLoads("Left");
        var added = new SteerableCharger(house.Host.Time) { SerialNumber = "New" };
        house.Host.Add("Left", added);
        house.SetLoad("Added", load => (load.ChargerPath, load.Mode) = ("/Left", FlexibleLoadMode.Normal));
        house.Stepped = () => added.Poll();
        await house.RunAsync(10);

        // Assert
        Assert.Equal(ControlState.Active, house.Manager.Control);
        house.CanSave = true;
        house.Manager.IsEnabled = false;
        await house.RunAsync(10);
        Assert.Equal([(false, 13), (false, 9)], house.Chargers.Values.Select(charger => (charger.Situation.IsPaused, charger.Situation.Current)));
        Assert.Empty(added.Commands);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task WhenNamesAreSwappedAndANumberIsMistypedSoonAfterTheFirstStart_ThenTheWallboxOfSomebodyElseWaits(int minutesBetween)
    {
        // Arrange: both are known, and the host is killed before anything more is saved.
        await using var house = new ControlledHouse("Left", "Right");
        (house.Chargers["Left"].SerialNumber, house.Chargers["Right"].SerialNumber) = ("Left", "Right");
        if (minutesBetween > 0)
        {
            house.RemoveLoad("Left");
            await house.RunAsync(minutesBetween);
            house.SetLoad("Left");
        }

        await house.StepAsync();
        house.IsRunning = false;

        // Act: the load Left gets the second wallbox, and the number of the first one is mistyped.
        house.SwapChargers("Left", "Right");
        house.Chargers["Left"].Replace("Other");
        house.Chargers["Left"].Poll();
        house.TakeCommands();
        house.Start();
        await house.RunAsync(14);

        // Assert
        Assert.DoesNotContain(house.Commands, command => command.Charger == "Left");
        Assert.Contains("the one with the serial number Left cannot be found", house.GetLoad("Right").ControlMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenNamesAreSwappedAndOneNumberIsMistypedAndTheOtherCannotBeRead_ThenTheWallboxOfSomebodyElseWaits()
    {
        // Arrange
        await using var house = new ControlledHouse("Left", "Right");
        (house.Chargers["Left"].SerialNumber, house.Chargers["Right"].SerialNumber) = ("Left", "Right");
        await house.RunAsync(30);

        // Act: the second one is now where the first one was, and can be any.
        house.Chargers["Left"].Replace("Other");
        house.Chargers["Left"].Poll();
        house.TakeCommands();
        await house.StepAsync();
        house.SwapChargers("Left", "Right");
        await house.StepAsync();
        house.Chargers["Right"].FailingProperty = nameof(SteerableCharger.SerialNumber);
        await house.RunAsync(13);

        // Assert
        Assert.DoesNotContain(house.Commands, command => command.Charger == "Left");
    }

    [Fact]
    public async Task WhenAWallboxWithoutAReadableNumberIsRenamedTwice_ThenNoFileOfItStays()
    {
        // Arrange
        await using var house = await StartWithPausedCarsAsync();
        house.Chargers["Left"].FailingProperty = nameof(SteerableCharger.SerialNumber);

        // Act
        foreach (var name in new[] { "First", "Second" })
        {
            house.MoveCharger("Left", name);
            house.SetLoads("Left");
            await house.RunAsync(5);
        }

        house.Chargers["Left"].FailingProperty = null;
        house.Manager.IsEnabled = false;
        await house.RunAsync(30);

        // Assert
        Assert.Equal([(false, 13), (false, 9)], house.Chargers.Values.Select(charger => (charger.Situation.IsPaused, charger.Situation.Current)));
        Assert.Empty(house.Data.GetDeviceFiles());
    }

    [Fact]
    public async Task WhenNumbersCannotBeReadAfterASwap_ThenNoWallboxGetsTheLimitOfTheOther()
    {
        // Arrange
        await using var house = await StartWithPausedCarsAsync();
        var limits = house.Chargers.Values.Select(charger => charger.Situation.Current).ToArray();

        // Act
        SetFailing(nameof(SteerableCharger.SerialNumber));
        house.SwapChargers("Left", "Right");
        await house.RunAsync(5);
        var messages = house.Manager.Loads.Values.Select(load => load.ControlMessage).ToArray();
        house.Manager.IsEnabled = false;
        await house.RunAsync(20);

        // Assert: nothing is sent, and the owner can see why.
        Assert.Equal(string.Empty, house.TakeCommands());
        Assert.Equal(limits, house.Chargers.Values.Select(charger => charger.Situation.Current));
        Assert.All(messages, message => Assert.Contains("serial number", message, StringComparison.Ordinal));
        Assert.Equal(2, house.Host.Logger.Messages.Count(message => message.Level == LogLevel.Warning && message.Message.Contains("serial number", StringComparison.Ordinal)));

        // Act
        SetFailing(null);
        await house.RunAsync(20);

        // Assert
        Assert.Equal([(false, 13), (false, 9)], house.Chargers.Values.Select(charger => (charger.Situation.IsPaused, charger.Situation.Current)));

        void SetFailing(string? property)
        {
            foreach (var charger in house.Chargers.Values)
            {
                charger.FailingProperty = property;
            }
        }
    }

    [Fact]
    public async Task WhenAWallboxHasReplacedAnotherOneLongAgo_ThenItIsStillKnownAfterTheNamesAreSwapped()
    {
        // Arrange: the replaced one is back as a spare without a load, so that only the present ones can be missing.
        await using var house = new ControlledHouse("Left", "Right");
        (house.Chargers["Left"].SerialNumber, house.Chargers["Right"].SerialNumber) = ("Former", "Right");
        await house.RunAsync(5);
        house.Chargers["Left"].Replace("Left");
        house.Chargers["Left"].Poll();
        await house.RunAsync(25);
        house.Host.Add("Spare", new SteerableCharger(house.Host.Time) { SerialNumber = "Former" });
        await house.RunAsync(10);
        house.IsRunning = false;

        // Act
        house.SwapChargers("Left", "Right");
        house.Chargers["Left"].Replace("Other");
        house.Chargers["Left"].Poll();
        house.TakeCommands();
        house.Start();
        await house.RunAsync(14);

        // Assert
        Assert.DoesNotContain(house.Commands, command => command.Charger == "Left");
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
            case "normal":
                house.GetLoad("Left").Mode = house.GetLoad("Right").Mode = FlexibleLoadMode.Normal;
                break;
            case "removed":
                // One after the other, as by hand.
                house.RemoveLoad("Left");
                await house.RunAsync(2);
                house.RemoveLoad("Right");
                break;
        }
    }

    /// <summary>Two cars whose owner has limited them to 13 and 9 A.</summary>
    private static async Task<ControlledHouse> StartWithPausedCarsAsync()
    {
        var house = new ControlledHouse("Left", "Right");
        foreach (var (name, current) in new[] { ("Left", 13), ("Right", 9) })
        {
            house.Chargers[name].SerialNumber = name;
            house.Chargers[name].Situation = house.Chargers[name].Situation with { Current = current };
            house.Chargers[name].Poll();
        }

        await house.RunUntilAsync(() => house.Chargers.Values.All(charger => charger.Situation.IsPaused));
        await house.RunAsync(5);
        house.TakeCommands();
        return house;
    }
}
