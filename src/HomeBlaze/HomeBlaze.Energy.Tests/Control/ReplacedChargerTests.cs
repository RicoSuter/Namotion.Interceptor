using System.Globalization;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing.Control;
using HomeBlaze.Energy.Tests.Testing.Graph;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.Energy.Tests.Control;

/// <summary>Another charger answers at the path of one that is paused, because its serial number was mistyped or because it was replaced.</summary>
public class ReplacedChargerTests
{
    private const string Number = "123";
    private const string OtherNumber = "456";

    [Fact]
    public async Task WhenAnotherChargerAnswersAndTheControlEnds_ThenTheFirstOneIsGivenBackWhenItsNumberIsBack()
    {
        // Arrange
        await using var house = await StartWithPausedCarAsync();

        // Act
        Replace(house, OtherNumber);
        house.Manager.IsEnabled = false;
        await house.RunAsync(30);

        // Assert: nothing is left to do, but the changes are kept and the owner can see why.
        Assert.Equal(string.Empty, house.TakeCommands());
        Assert.Single(house.Data.GetDeviceFiles());
        Assert.Equal((ControlState.Off, LoadControlState.NotControlled), (house.Manager.Control, house.Load.Control));
        Assert.Contains("The wallbox with the serial number 123 cannot be found", house.Manager.ControlMessage, StringComparison.Ordinal);

        // Act
        Replace(house, Number);
        await house.RunAsync(15);

        // Assert
        Assert.Equal("Resume, 13 A", house.TakeCommands());
        Assert.Empty(house.Data.GetDeviceFiles());
        Assert.Null(house.Manager.ControlMessage);
        Assert.Null(house.Load.ControlMessage);
    }

    [Fact]
    public async Task WhenTheHostStopsWhileTheOtherChargerGetsItsFirstCommand_ThenThatOneIsGivenBack()
    {
        // Arrange: only the changes of the first charger are known when the command begins.
        await using var house = await StartWithPausedCarAsync("Slow");
        Replace(house, OtherNumber);
        var gate = new TaskCompletionSource();
        var isCalled = new TaskCompletionSource();
        house.Charger.Answer = () =>
        {
            isCalled.TrySetResult();
            return gate.Task;
        };
        for (var step = 0; step < 100 && !isCalled.Task.IsCompleted; step++)
        {
            await house.StepAsync(waitsForCalls: false);
            await Task.WhenAny(isCalled.Task, house.Loop.Loads.First().Controller.Completion).WaitAsync(TestTimeouts.Default);
        }

        Assert.True(isCalled.Task.IsCompleted, house.Describe());

        // Act
        var stopping = house.Loop.StopAsync(CancellationToken.None);
        gate.SetResult();
        await stopping;

        // Assert
        Assert.Equal("6 A, 16 A", house.TakeCommands());
        Assert.Equal((false, 16), (house.Charger.Situation.IsPaused, house.Charger.Situation.Current));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenAnotherChargerAnswers_ThenItRunsByItselfForFifteenMinutes(bool wasSteered)
    {
        // Arrange
        await using var house = wasSteered ? await StartWithPausedCarAsync() : await StartWithFreeCarAsync();

        // Act
        Replace(house, OtherNumber);
        house.Load.Mode = FlexibleLoadMode.Optimize;
        var until = house.Now.AddSeconds(30).AddMinutes(15);
        await house.RunAsync(15);

        // Assert
        Assert.Equal(string.Empty, house.TakeCommands());
        Assert.Equal((LoadControlState.NotControlled, null), (house.Load.Control, house.Load.RequestedPower));
        Assert.StartsWith(GetMessage(until), house.Load.ControlMessage, StringComparison.Ordinal);

        // Act: a charger that was really replaced.
        await house.RunAsync(10);

        // Assert
        Assert.Equal("6 A, Pause", house.TakeCommands());
        Assert.DoesNotContain("Another wallbox has answered", house.Load.ControlMessage ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheHostRestartsAfterAnotherChargerHasAnswered_ThenItStillWaits()
    {
        // Arrange
        await using var house = await StartWithPausedCarAsync();
        Replace(house, OtherNumber);
        var until = house.Now.AddSeconds(30).AddMinutes(15);
        await house.RunAsync(5);

        // Act
        house.Start();
        await house.RunAsync(10);

        // Assert
        Assert.Equal(string.Empty, house.TakeCommands());
        Assert.StartsWith(GetMessage(until), house.Load.ControlMessage, StringComparison.Ordinal);
        await house.RunAsync(10);
        Assert.Equal("6 A, Pause", house.TakeCommands());
    }

    [Fact]
    public async Task WhenAMistypedNumberIsCorrected_ThenTheFirstChargerIsSteeredOnAndTheOtherOneGotNoCommand()
    {
        // Arrange
        await using var house = await StartWithPausedCarAsync();
        Replace(house, OtherNumber);
        await house.RunAsync(14);
        Assert.Equal(string.Empty, house.TakeCommands());

        // Act
        Replace(house, Number);
        await house.RunAsync(1);

        // Assert: its number was known, so nothing waits.
        Assert.Equal(string.Empty, house.TakeCommands());
        Assert.Equal((LoadControlState.Steering, true), (house.Load.Control, house.Charger.Situation.IsPaused));
        Assert.Null(house.Load.ControlMessage);
    }

    [Fact]
    public async Task WhenTheSameNumberIsMistypedAgainAfterACorrectionThatNobodyHasSeen_ThenTheWaitBeginsAgain()
    {
        // Arrange: it was corrected while the control was off.
        await using var house = await StartWithFreeCarAsync();
        house.Load.Mode = FlexibleLoadMode.Optimize;
        Replace(house, OtherNumber);
        await house.RunAsync(5);
        house.Manager.IsEnabled = false;
        Replace(house, Number);
        await house.RunAsync(12);

        // Act
        Replace(house, OtherNumber);
        house.Manager.IsEnabled = true;
        await house.RunAsync(14);

        // Assert
        Assert.Equal(string.Empty, house.TakeCommands());
    }

    [Fact]
    public async Task WhenTheSameNumberIsMistypedAgainAfterAMinute_ThenTheWaitBeginsAgain()
    {
        // Arrange
        await using var house = await StartWithPausedCarAsync();
        Replace(house, OtherNumber);
        await house.RunAsync(10);
        Replace(house, Number);
        await house.RunAsync(1);

        // Act
        Replace(house, OtherNumber);
        await house.RunAsync(14);

        // Assert
        Assert.Equal(string.Empty, house.TakeCommands());
    }

    [Fact]
    public async Task WhenAWrongNumberThatHasStayedForLongIsMistypedAgain_ThenItWaitsAgain()
    {
        // Arrange: the charger of somebody else became known meanwhile and was paused.
        await using var house = await StartWithPausedCarAsync();
        Replace(house, OtherNumber);
        await house.RunAsync(30);
        Assert.Equal("6 A, Pause", house.TakeCommands());
        Replace(house, Number);
        await house.RunAsync(5);
        Assert.Equal(string.Empty, house.TakeCommands());

        // Act
        Replace(house, OtherNumber);
        await house.RunAsync(14);

        // Assert: it is only given back.
        Assert.Equal("Resume, 16 A", house.TakeCommands());
        Assert.Equal(LoadControlState.NotControlled, house.Load.Control);
        Assert.Contains("Another wallbox has answered", house.Load.ControlMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenAChargerThatWasKnownBeforeComesBackToItsPlace_ThenTheOthersStayKnown()
    {
        // Arrange: the second one was known while the first one was followed, and now has its place.
        await using var house = new ControlledHouse("First", "Second");
        (house.Chargers["First"].SerialNumber, house.Chargers["Second"].SerialNumber) = (Number, OtherNumber);
        await house.RunAsync(30);
        house.MoveCharger("First", "Gone");
        house.Remove("Gone");
        house.RemoveLoad("Second");
        house.MoveCharger("Second", "First");
        await house.RunAsync(30);
        house.MoveCharger("Second", "Gone");
        house.Remove("Gone");
        house.Host.Add("Gone", house.Chargers["First"]);
        house.MoveCharger("First", "First");
        await house.RunAsync(5);

        // Act
        house.MoveCharger("First", "Gone");
        house.Remove("Gone");
        house.Host.Add("Gone", house.Chargers["Second"]);
        house.MoveCharger("Second", "First");
        await house.RunAsync(2);

        // Assert
        Assert.Equal((LoadControlState.Steering, null), (house.GetLoad("First").Control, house.Loop.Loads.First().Session.WaitingUntil));
    }

    [Fact]
    public async Task WhenAChargerComesBackAndTheOneAtItsPlaceMoves_ThenBothStayKnown()
    {
        // Arrange: the second one is new at the place of the first one.
        await using var house = new ControlledHouse("First", "Second");
        (house.Chargers["First"].SerialNumber, house.Chargers["Second"].SerialNumber) = (Number, OtherNumber);
        house.RemoveLoad("Second");
        await house.RunAsync(20);
        house.MoveCharger("First", "Gone");
        house.Remove("Gone");
        house.MoveCharger("Second", "First");
        await house.RunAsync(30);
        Assert.Equal(2, house.Data.GetChargerFiles().Length);

        // Act
        house.MoveCharger("Second", "Other");
        house.Host.Add("Gone", house.Chargers["First"]);
        house.MoveCharger("First", "First");
        await house.RunAsync(5);

        // Assert
        Assert.Equal(2, house.Data.GetChargerFiles().Length);
        Assert.Null(house.Loop.Loads.First().Session.WaitingUntil);
    }

    [Fact]
    public async Task WhenTheMissingChargerWasFoundDuringTheWait_ThenTheNewOneIsNotForgottenLater()
    {
        // Arrange: the second one is new at the place of the first one, which is soon there under another name.
        await using var house = new ControlledHouse("First", "Second");
        (house.Chargers["First"].SerialNumber, house.Chargers["Second"].SerialNumber) = (Number, OtherNumber);
        house.RemoveLoad("Second");
        await house.RunAsync(20);
        house.MoveCharger("First", "Elsewhere");
        house.Remove("Elsewhere");
        house.MoveCharger("Second", "First");
        await house.RunAsync(5);
        house.Host.Add("Elsewhere", house.Chargers["First"]);
        await house.RunAsync(5);

        // Act: then it gets its place back, and the new one is away.
        house.MoveCharger("Second", "Gone");
        house.Remove("Gone");
        house.MoveCharger("First", "First");
        await house.RunAsync(5);

        // Assert
        Assert.Equal(2, house.Data.GetChargerFiles().Length);
    }

    [Fact]
    public async Task WhenAWallboxIsAddedAfterAMistypedNumberWasCorrected_ThenItIsSteeredAtOnce()
    {
        // Arrange: all known ones are there, and the mistyped number was never known.
        await using var house = await StartWithPausedCarAsync();
        Replace(house, OtherNumber);
        await house.RunAsync(5);
        Replace(house, Number);
        await house.RunAsync(5);

        // Act
        var added = new SteerableCharger(house.Host.Time) { SerialNumber = "789" };
        added.Poll();
        house.Host.Add("Added", added);
        house.SetLoad("Added");
        house.Stepped = () => added.Poll();

        // Assert
        await house.RunUntilAsync(() => house.GetLoad("Added").Control == LoadControlState.Steering, 3);
    }

    [Fact]
    public async Task WhenTheSameNumberIsMistypedAgainWhileTheHostIsDown_ThenTheWaitBeginsAgain()
    {
        // Arrange
        await using var house = await StartWithPausedCarAsync();
        Replace(house, OtherNumber);
        await house.RunAsync(5);
        house.IsRunning = false;
        await house.RunAsync(5);

        // Act: it was corrected meanwhile, and the next start is before the end of the first wait.
        house.Start();
        await house.RunAsync(14);

        // Assert
        Assert.Equal(string.Empty, house.TakeCommands());
    }

    [Fact]
    public async Task WhenNoChargerAnswersToTheMistypedNumber_ThenTheFirstOneIsSteeredAtOnceAfterwards()
    {
        // Arrange
        await using var house = await StartWithPausedCarAsync();
        house.Charger.IsReachable = false;
        Replace(house, OtherNumber);
        await house.RunAsync(3);

        // Act
        house.Charger.IsReachable = true;
        Replace(house, Number);
        await house.RunAsync(1);

        // Assert
        Assert.Equal(string.Empty, house.TakeCommands());
        Assert.Equal(LoadControlState.Steering, house.Load.Control);
    }

    [Fact]
    public async Task WhenTheNumberWasNotKnownBefore_ThenTheChargerIsSteeredAtOnce()
    {
        // Arrange: the first setup.
        await using var house = new ControlledHouse();
        await house.RunUntilAsync(() => house.Charger.Situation.IsPaused, 12);
        await house.RunAsync(5);
        house.TakeCommands();

        // Act
        house.Charger.SerialNumber = Number;
        await house.RunAsync(5);

        // Assert
        Assert.Equal((string.Empty, LoadControlState.Steering), (house.TakeCommands(), house.Load.Control));
    }

    [Fact]
    public async Task WhenAnotherChargerAnswersOnACableOfTheManager_ThenItsMeasuredPowerCounts()
    {
        // Arrange: both charge with 10 A.
        await using var house = new ControlledHouse("First", "Second") { Production = 20_000m };
        house.Charger.SerialNumber = Number;
        house.SetCable(20m);
        await house.RunAsync(60);
        Assert.All(house.Chargers.Values, charger => Assert.Equal(10, charger.Situation.Current));

        // Act: the other one charges with 16 A.
        Replace(house, OtherNumber);
        await house.RunAsync(8);

        // Assert
        Assert.True(house.Chargers["Second"].Situation.IsPaused, house.Describe());
        Assert.Equal((16, false), (house.Charger.Situation.Current, house.Charger.Situation.IsPaused));
    }

    /// <summary>Changes the number as the owner does in the settings, and lets the charger with it answer.</summary>
    private static void Replace(ControlledHouse house, string serialNumber)
    {
        house.Charger.Replace(serialNumber);
        house.Charger.Poll();
    }

    private static string GetMessage(DateTimeOffset until) =>
        $"Another wallbox has answered at its place. The energy manager controls it from {until:HH:mm} on.";

    /// <summary>A car that the manager has never steered, because of its mode.</summary>
    private static async Task<ControlledHouse> StartWithFreeCarAsync()
    {
        var house = new ControlledHouse();
        house.Charger.SerialNumber = Number;
        house.Load.Mode = FlexibleLoadMode.Normal;
        await house.RunAsync(20);
        Assert.Empty(house.Commands);
        return house;
    }

    private static async Task<ControlledHouse> StartWithPausedCarAsync(string name = "Car")
    {
        var house = new ControlledHouse(name);
        house.Charger.SerialNumber = Number;
        house.Charger.Situation = house.Charger.Situation with { Current = 13 };
        house.Charger.Poll();
        await house.RunUntilAsync(() => house.Charger.Situation.IsPaused);
        await house.RunAsync(5);
        house.TakeCommands();
        return house;
    }
}
