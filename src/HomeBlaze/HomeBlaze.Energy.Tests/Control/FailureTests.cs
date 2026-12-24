using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Control;
using HomeBlaze.Energy.Control.Notices;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing.Control;
using HomeBlaze.Energy.Tests.Testing.Graph;
using Microsoft.Extensions.Logging;

namespace HomeBlaze.Energy.Tests.Control;

/// <summary>Devices and clouds that do not do what they are asked for.</summary>
public class FailureTests
{
    [Fact]
    public async Task WhenAChargerRefusesCommands_ThenItIsGivenBackForAnHour()
    {
        // Arrange
        await using var house = new ControlledHouse();
        house.Charger.Respond = command => command == "16 A" ? CommandResult.Accepted : CommandResult.Failed;
        house.Production = 5000m;

        // Act
        await house.RunUntilAsync(() => house.Load.Control == LoadControlState.Refused);

        // Assert: three tries, each later than the last one, and then back to the limit of the owner.
        await house.RunAsync(5);
        Assert.Equal("6 A, 6 A, 6 A, 16 A", house.TakeCommands());
        Assert.Equal("6 A failed.", house.Events.Single(entry => entry.Kind == ControlEventKind.CommandsRefused).Message);
        Assert.Contains(ControlTexts.Refused, house.Load.ControlMessage, StringComparison.Ordinal);
        await house.RunAsync(50);
        Assert.Equal(string.Empty, house.TakeCommands());

        // Act
        house.Charger.Respond = _ => CommandResult.Accepted;
        await house.RunAsync(13);

        // Assert
        Assert.Equal(LoadControlState.Steering, house.Load.Control);
        Assert.Equal("6 A", house.TakeCommands());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAChargerDoesNotAnswerForSomeMinutes_ThenItHasRefusedNothing(bool hasNewSerialNumber)
    {
        // Arrange: it refuses two commands, and is unknown before the third one. A library can also refuse to send one before the charger has answered.
        await using var house = new ControlledHouse();
        house.Load.ReportingDelay = TimeSpan.Zero;
        house.Charger.SerialNumber = "123";
        house.Charger.Respond = _ => CommandResult.Failed;
        await house.RunUntilAsync(() => house.Commands.Count == 2);
        await house.RunAsync(1);

        // Act
        house.Charger.IsReachable = false;
        house.Charger.Replace(hasNewSerialNumber ? "456" : "123");
        house.Stepped = () => Assert.NotEqual(LoadControlState.Refused, house.Load.Control);
        await house.RunAsync(5);

        // Assert
        house.Charger.Respond = _ => CommandResult.Accepted;
        house.Charger.IsReachable = true;
        house.Charger.Replace("123");
        await house.RunUntilAsync(() => house.Load.Control == LoadControlState.Steering, 5);
        Assert.DoesNotContain(house.Events, entry => entry.Kind == ControlEventKind.CommandsRefused);
    }

    [Theory]
    [InlineData(6, 0)]
    [InlineData(6, 90)]
    [InlineData(30, 0)]
    [InlineData(30, 90)]
    public async Task WhenTheCloudIsBackWithoutSun_ThenAPausedCarStaysPausedUntilThereIsSomeAgain(int minutes, int lag)
    {
        // Arrange
        await using var house = await HandBackTests.StartWithPausedCarAsync();
        house.Charger.Lag = TimeSpan.FromSeconds(lag);
        var energy = 0m;
        house.Stepped = () => energy += house.Charger.Situation.Power / 120m;

        // Act
        for (var outage = 0; outage < 5; outage++)
        {
            house.Charger.IsReachable = false;
            await house.RunAsync(minutes);
            house.Charger.IsReachable = true;
            await house.RunAsync(60);
        }

        // Assert
        Assert.Equal((0m, true), (energy, house.Charger.Situation.IsPaused));

        // Act
        house.Production = 8000m;
        await house.RunAsync(20);

        // Assert
        Assert.False(house.Charger.Situation.IsPaused);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(90, false)]
    [InlineData(0, true)]
    [InlineData(90, true)]
    public async Task WhenAFailedResumeHasArrivedDuringAnOutage_ThenTheCarIsPausedAgainAndStillGivenBack(int lag, bool showsOldState)
    {
        // Arrange
        await using var house = await HandBackTests.StartWithPausedCarAsync();
        house.Charger.Lag = TimeSpan.FromSeconds(lag);
        house.Charger.IsReachable = false;
        await house.RunUntilAsync(() => house.Commands.Any(command => command.Command == "Resume"));

        // Act: it takes effect, and the cloud can show the pause from before once more when it is back.
        house.Charger.Situation = house.Charger.Situation with { IsPaused = false };
        await house.RunAsync(5);
        var polls = 0;
        house.ShowsOldState = _ => showsOldState && polls++ == 0;
        house.Charger.IsReachable = true;
        var start = house.Now;
        await house.RunUntilAsync(() => house.Charger.Situation.IsPaused);

        // Assert: after the poll that shows the pause, or after the minimum time of a car that is shown to charge.
        Assert.InRange(house.Now - start, TimeSpan.Zero, TimeSpan.FromMinutes(showsOldState ? 2.5 : 10));
        await house.RunAsync(20);
        Assert.Equal((true, LoadControlState.Steering), (house.Charger.Situation.IsPaused, house.Load.Control));

        // Act
        house.Manager.IsEnabled = false;
        await house.RunAsync(10);

        // Assert
        Assert.Equal((false, 13), (house.Charger.Situation.IsPaused, house.Charger.Situation.Current));
        Assert.Empty(house.Data.GetDeviceFiles());
    }

    [Fact]
    public async Task WhenTheControlIsSwitchedOnJustAfterACarWasGivenBack_ThenItKeepsItsMinimumTime()
    {
        // Arrange: the first tries to give it back have failed, and the host was restarted.
        await using var house = await HandBackTests.StartWithPausedCarAsync();
        house.Charger.IsReachable = false;
        await house.StopAsync();
        house.Manager.IsEnabled = false;
        house.Start();
        house.Charger.IsReachable = true;
        await house.RunUntilAsync(() => !house.Charger.Situation.IsPaused);

        // Act
        house.Manager.IsEnabled = true;
        await house.RunAsync(5);

        // Assert
        Assert.False(house.Charger.Situation.IsPaused);
    }

    [Fact]
    public async Task WhenTheNextCarIsPluggedInAfterTwoRefusals_ThenTheyDoNotCountForIt()
    {
        // Arrange
        await using var house = new ControlledHouse { Production = 5000m };
        house.Charger.Respond = _ => CommandResult.Failed;
        await house.RunUntilAsync(() => house.Commands.Count == 2);

        // Act
        house.Charger.Situation = house.Charger.Situation with { IsPluggedIn = false };
        await house.RunAsync(3);
        house.TakeCommands();
        house.Charger.Situation = house.Charger.Situation with { IsPluggedIn = true };
        await house.RunUntilAsync(() => house.Commands.Count == 2);
        await house.RunAsync(0.5);

        // Assert
        Assert.NotEqual(LoadControlState.Refused, house.Load.Control);
        await house.RunUntilAsync(() => house.Load.Control == LoadControlState.Refused, 60);
    }

    [Fact]
    public async Task WhenAChargerRefusesToResumeWithoutACar_ThenTheNextCarIsStillSteered()
    {
        // Arrange: it stays paused without a car, and only resumes with one.
        await using var house = await HandBackTests.StartWithPausedCarAsync();
        house.Charger.Situation = house.Charger.Situation with { IsPluggedIn = false };
        await house.RunAsync(60);
        Assert.InRange(house.Commands.Count(command => command.Command == "Resume"), 3, 60);

        // Act
        house.Stepped = () => Assert.NotEqual(LoadControlState.Refused, house.Load.Control);
        house.Charger.Situation = house.Charger.Situation with { IsPluggedIn = true, IsPaused = false };
        await house.RunAsync(20);

        // Assert
        Assert.Equal((LoadControlState.Steering, true), (house.Load.Control, house.Charger.Situation.IsPaused));
        Assert.DoesNotContain(house.Events, entry => entry.Kind == ControlEventKind.CommandsRefused);
    }

    [Fact]
    public async Task WhenAChargerRefusesToResume_ThenItIsTriedLessAndLess()
    {
        // Arrange
        await using var house = await HandBackTests.StartWithPausedCarAsync();
        house.Charger.Respond = _ => CommandResult.Failed;
        house.Manager.IsEnabled = false;

        // Act
        await house.RunAsync(24 * 60);

        // Assert: at most every 10 min, each time both commands.
        Assert.InRange(house.Commands.Count, 2 * 140, 2 * 150);
        house.TakeCommands();
        house.Charger.Respond = _ => CommandResult.Accepted;
        await house.RunAsync(30);
        Assert.Equal("Resume, 13 A", house.TakeCommands());
        Assert.Empty(house.Data.GetDeviceFiles());
    }

    [Fact]
    public async Task WhenACommandIsAcceptedButLost_ThenItIsSentAgainWhenAReadingShowsIt()
    {
        // Arrange
        await using var house = new ControlledHouse();
        var count = 0;
        house.Charger.Respond = _ => count++ < 3 ? CommandResult.AcceptedButLost : CommandResult.Accepted;
        house.Production = 5000m;

        // Act
        await house.RunUntilAsync(() => house.Charger.Situation.Current == 6);

        // Assert
        Assert.Equal("6 A, 6 A, 6 A, 6 A", house.TakeCommands());
        Assert.InRange(house.Now.TimeOfDay.TotalMinutes, 8, 20);
    }

    [Fact]
    public async Task WhenAChargerDoesNotAnswer_ThenTheOtherOneIsStillSteered()
    {
        // Arrange: the first call never ends and ignores its cancellation.
        await using var house = new ControlledHouse("Slow", "Fast");
        var isHanging = true;
        house.Chargers["Slow"].Answer = () => isHanging ? Task.Delay(Timeout.Infinite) : Task.CompletedTask;

        // Act
        await house.RunAsync(12, waitsForCalls: false);

        // Assert
        Assert.Contains(house.Commands, command => command is { Charger: "Fast", Command: "Pause" });
        Assert.Contains("does not answer", house.GetLoad("Slow").ControlMessage, StringComparison.Ordinal);

        // Act
        isHanging = false;
        house.Manager.IsEnabled = false;

        // Until the call that hangs was given up. After it, each call has to end in its step, because the time of the test passes faster than a thread runs.
        await house.RunAsync(3, waitsForCalls: false);
        await house.RunAsync(12);

        // Assert
        Assert.Equal((false, 16), (house.Chargers["Slow"].Situation.IsPaused, house.Chargers["Slow"].Situation.Current));
        Assert.Empty(house.Data.GetDeviceFiles());
    }

    [Fact]
    public async Task WhenTheStateCannotBeSaved_ThenNothingIsSteered()
    {
        // Arrange: a file is where the folder should be.
        await using var house = new ControlledHouse();
        Directory.CreateDirectory(house.Data.DataDirectory);
        await File.WriteAllTextAsync(Path.Combine(house.Data.DataDirectory, "EnergyControl"), "x");

        // Act
        await house.RunAsync(30);

        // Assert
        Assert.Empty(house.Commands);
        Assert.StartsWith(ControlTexts.SavingFailed, house.Load.ControlMessage, StringComparison.Ordinal);
        Assert.DoesNotContain(ControlTexts.Refused, house.Load.ControlMessage, StringComparison.Ordinal);
        Assert.Single(house.Events, entry => entry.Kind == ControlEventKind.SavingFailed);
        Assert.DoesNotContain(house.Events, entry => entry.Kind == ControlEventKind.CommandsRefused);

        // Act: it is tried again soon, unlike with a device that refuses.
        File.Delete(Path.Combine(house.Data.DataDirectory, "EnergyControl"));
        await house.RunAsync(12);

        // Assert
        Assert.NotEmpty(house.Commands);
    }

    [Fact]
    public async Task WhenThereIsNoDataDirectory_ThenNothingIsControlled()
    {
        // Arrange
        await using var house = new ControlledHouse();
        var loop = new ControlLoop(house.Manager, house.Registry, dataDirectory: null, house.Host.Logger, house.Events.Add);

        // Act
        loop.Step();

        // Assert
        Assert.Equal(ControlState.Error, house.Manager.Control);
        Assert.Contains("data directory", house.Manager.ControlMessage, StringComparison.Ordinal);
        Assert.Empty(loop.Loads);
        Assert.Contains(house.Events, entry => entry.Kind == ControlEventKind.ControlFailed);
    }

    [Fact]
    public async Task WhenAStepFailsForSomeMinutes_ThenTheDevicesAreGivenBack()
    {
        // Arrange: a library that throws.
        await using var house = new ControlledHouse("Car", "Other");
        var failing = new SteerableCharger(house.Host.Time);
        house.Host.Add("Failing", failing);
        house.Manager.Loads = new Dictionary<string, FlexibleLoadAdapter>(house.Manager.Loads) { ["Failing"] = new ChargerLoad { ChargerPath = "/Failing", Mode = FlexibleLoadMode.Normal } };
        await house.RunUntilAsync(() => house.Charger.Situation.IsPaused);
        house.TakeCommands();

        // Act
        failing.FailingProperty = nameof(failing.ChargeLevel);
        await house.RunAsync(2);
        Assert.Equal((true, ControlState.Error), (house.Charger.Situation.IsPaused, house.Manager.Control));
        await house.RunAsync(5);

        // Assert
        Assert.All(house.Chargers.Values, charger => Assert.Equal((false, 16), (charger.Situation.IsPaused, charger.Situation.Current)));
        Assert.Single(house.Host.Logger.Messages, message => message.Level == LogLevel.Error);

        // Act
        failing.FailingProperty = null;
        await house.RunAsync(20);

        // Assert
        Assert.Equal(ControlState.Active, house.Manager.Control);
        Assert.True(house.Charger.Situation.IsPaused);
    }

    [Theory]
    [InlineData(nameof(SteerableCharger.IsPluggedIn), "nothing")]
    [InlineData(nameof(SteerableCharger.IsPluggedIn), "disabled")]
    [InlineData(nameof(SteerableCharger.IsPluggedIn), "invalid")]
    [InlineData(nameof(SteerableCharger.ChargingCurrentLimit), "nothing")]
    [InlineData(nameof(SteerableCharger.ChargingCurrentLimit), "disabled")]
    [InlineData(nameof(SteerableCharger.ChargingCurrentLimit), "invalid")]
    [InlineData(nameof(SteerableCharger.SerialNumber), "disabled")]
    [InlineData(nameof(SteerableCharger.SerialNumber), "invalid")]
    public async Task WhenALibraryThrowsForGood_ThenTheOtherCarIsStillGivenBack(string property, string change)
    {
        // Arrange
        await using var house = await HandBackTests.StartWithPausedCarAsync();
        var failing = new SteerableCharger(house.Host.Time) { SerialNumber = "Failing" };
        house.Host.Add("Failing", failing);
        house.Manager.Loads = new Dictionary<string, FlexibleLoadAdapter> { ["Failing"] = new ChargerLoad { ChargerPath = "/Failing" }, ["Car"] = house.Load };
        await house.RunAsync(5);
        house.TakeCommands();

        // Act
        failing.FailingProperty = property;
        house.Manager.IsEnabled = change != "disabled";
        house.Manager.Site.GridMeters = change == "invalid" ? [] : house.Manager.Site.GridMeters;
        await house.RunAsync(15);

        // Assert
        Assert.Equal("Resume, 13 A", house.TakeCommands());
    }

    [Fact]
    public async Task WhenTheSerialNumberCannotBeRead_ThenTheWallboxIsLeftAloneAndTheOtherOneIsStillSteered()
    {
        // Arrange
        await using var house = new ControlledHouse("Failing", "Car");
        house.Chargers["Failing"].SerialNumber = "Failing";
        await house.RunUntilAsync(() => house.Chargers.Values.All(charger => charger.Situation.IsPaused));
        house.TakeCommands();

        // Act
        house.Chargers["Failing"].FailingProperty = nameof(SteerableCharger.SerialNumber);
        house.Production = 8_000m;
        await house.RunAsync(20);

        // Assert
        Assert.Equal((ControlState.Active, false), (house.Manager.Control, house.Chargers["Car"].Situation.IsPaused));
        Assert.DoesNotContain(house.Commands, command => command.Charger == "Failing");
        Assert.Contains("serial number", house.GetLoad("Failing").ControlMessage, StringComparison.Ordinal);

        // Act
        house.Chargers["Failing"].FailingProperty = null;
        house.Production = 20_000m;
        await house.RunAsync(20);

        // Assert
        Assert.False(house.Chargers["Failing"].Situation.IsPaused);
    }

    [Theory]
    [InlineData(nameof(SteerableCharger.IsPluggedIn), false)]
    [InlineData(nameof(SteerableCharger.IsPluggedIn), true)]
    [InlineData(nameof(SteerableCharger.ChargeLevel), true)]
    [InlineData(nameof(SteerableCharger.ChargingCurrentLimit), false)]
    [InlineData(nameof(SteerableCharger.ChargingCurrentLimit), true)]
    public async Task WhenALibraryThrowsForGood_ThenThePageSaysWhatIsTrue(string property, bool isFileError)
    {
        // Arrange: on a cable, so that the limits of all wallboxes are asked for.
        await using var house = new ControlledHouse("Failing", "Car");
        house.SetCable(16m);
        await house.RunUntilAsync(() => house.Chargers.Values.All(charger => charger.Situation.IsPaused));

        // Act
        var failing = house.Chargers["Failing"];
        failing.FailingError = isFileError ? new IOException("Broken.") : failing.FailingError;
        failing.FailingProperty = property;
        await house.RunAsync(2);
        var first = house.Manager.ControlNotices[0].Text;
        await house.RunAsync(15);

        // Assert
        Assert.Equal((ControlTexts.UnexpectedError(house.Manager), ControlTexts.LastingError(house.Manager)), (first, house.Manager.ControlNotices[0].Text));
        Assert.Equal((LoadControlState.NotControlled, false), (house.GetLoad("Car").Control, house.Chargers["Car"].Situation.IsPaused));
    }

    [Fact]
    public async Task WhenASettingIsWrongAndALibraryThrows_ThenTheOwnerOnlyReadsThatTheSettingIsWrong()
    {
        // Arrange
        await using var house = new ControlledHouse("Failing", "Car");
        await house.RunUntilAsync(() => house.Chargers.Values.All(charger => charger.Situation.IsPaused));

        // Act
        house.Chargers["Failing"].FailingProperty = nameof(SteerableCharger.ChargingCurrentLimit);
        house.Manager.Site.GridMeters = [];
        var notices = new List<ControlNoticeKind>();
        house.Stepped = () => notices.Add(house.Manager.ControlNotices[0].Kind);
        await house.RunAsync(5);

        // Assert
        Assert.All(notices, kind => Assert.Equal(ControlNoticeKind.InvalidConfiguration, kind));
        Assert.False(house.Chargers["Car"].Situation.IsPaused);
        Assert.Single(house.Host.Logger.Messages, message => message.Level == LogLevel.Error && message.Message.Contains("/Failing", StringComparison.Ordinal) && message.Message.Contains("read", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenALibraryThrowsWhileItsControlEnds_ThenItIsLoggedOnce()
    {
        // Arrange
        await using var house = await HandBackTests.StartWithPausedCarAsync();

        // Act
        house.Charger.FailingProperty = nameof(SteerableCharger.IsPluggedIn);
        house.Manager.IsEnabled = false;
        await house.RunAsync(5);

        // Assert
        Assert.Single(house.Host.Logger.Messages, message => message.Level == LogLevel.Error && message.Message.Contains("/Car", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenADeviceBreaksWhileTheManagerStops_ThenTheOthersAreGivenBackAndTheNextStartHasAllDevices()
    {
        // Arrange
        await using var house = await HandBackTests.StartWithPausedCarAsync();
        var failing = new SteerableCharger(house.Host.Time);
        house.Host.Add("Failing", failing);
        house.Manager.Loads = new Dictionary<string, FlexibleLoadAdapter> { ["Failing"] = new ChargerLoad { ChargerPath = "/Failing", Mode = FlexibleLoadMode.Normal }, ["Car"] = house.Load };
        await house.RunAsync(2);
        failing.FailingProperty = nameof(failing.ChargingCurrentLimit);

        // Act
        await house.Loop.StopAsync(CancellationToken.None);

        // Assert
        Assert.Equal("Resume, 13 A", house.TakeCommands());
        failing.FailingProperty = null;
        house.Loop = house.CreateLoop(house.Manager);
        await house.RunAsync(5);
        Assert.Equal(ControlState.Active, house.Manager.Control);
    }

    [Fact]
    public async Task WhenStepsFailAllTheTimeAndAChargerRefusesToResume_ThenItIsTriedLessAndLess()
    {
        // Arrange
        await using var house = await HandBackTests.StartWithPausedCarAsync();
        var failing = new SteerableCharger(house.Host.Time);
        house.Host.Add("Failing", failing);
        house.Manager.Loads = new Dictionary<string, FlexibleLoadAdapter> { ["Car"] = house.Load, ["Failing"] = new ChargerLoad { ChargerPath = "/Failing", Mode = FlexibleLoadMode.Normal } };
        await house.RunAsync(2);
        failing.FailingProperty = nameof(failing.ChargeLevel);
        house.Charger.Respond = _ => CommandResult.Failed;

        // Act
        await house.RunAsync(12 * 60);

        // Assert: at most every 10 min, each time both commands.
        Assert.InRange(house.Commands.Count, 2 * 65, 2 * 80);
    }

    [Fact]
    public async Task WhenAStepFails_ThenTheMessageNamesTheLoadAndNothingIsReportedBeforeTheDevicesAreGivenBack()
    {
        // Arrange
        await using var house = await HandBackTests.StartWithPausedCarAsync();
        var failing = new SteerableCharger(house.Host.Time);
        house.Host.Add("Failing", failing);
        house.Manager.Loads = new Dictionary<string, FlexibleLoadAdapter> { ["Car"] = house.Load, ["Heater"] = new ChargerLoad { ChargerPath = "/Failing", Mode = FlexibleLoadMode.Normal } };
        await house.RunAsync(2);

        // Act
        failing.FailingProperty = nameof(failing.ChargeLevel);
        await house.RunAsync(2);

        // Assert
        Assert.Equal(
            $"{ControlTexts.UnexpectedError(house.Manager)} (Unexpected error of the load 'Heater': Broken.)",
            house.Manager.ControlMessage);
        Assert.DoesNotContain(house.Events, entry => entry.Kind == ControlEventKind.ControlFailed);
        Assert.DoesNotContain(house.Host.Logger.Messages, message => message.Message.Contains("controls nothing", StringComparison.Ordinal));

        // Act
        await house.RunAsync(10);

        // Assert
        Assert.Equal($"{ControlTexts.LastingError(house.Manager)} (Unexpected error of the load 'Heater': Broken.)", house.Manager.ControlMessage);
        Assert.Single(house.Events, entry => entry.Kind == ControlEventKind.ControlFailed);
        Assert.Single(
            house.Host.Logger.Messages,
            message => message.Message.EndsWith($"controls nothing: {ControlTexts.LastingError(house.Manager)} (Unexpected error of the load 'Heater': Broken.)", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(VehicleStart.Never)]
    [InlineData(VehicleStart.Later)]
    public async Task WhenACarDoesNotStartAfterAPause_ThenItStaysOnForTheSession(VehicleStart start)
    {
        // Arrange
        await using var house = await HandBackTests.StartWithPausedCarAsync();
        house.Charger.Situation = house.Charger.Situation with { WantsPower = false };
        house.Production = 8000m;

        // Act
        await house.RunUntilAsync(() => house.Events.Exists(entry => entry.Kind == ControlEventKind.DidNotStart));
        house.Production = 0m;
        house.Charger.Situation = house.Charger.Situation with { WantsPower = start == VehicleStart.Later };
        await house.RunAsync(60);

        // Assert
        Assert.Single(house.Events, entry => entry.Kind == ControlEventKind.DidNotStart);
        Assert.False(house.Charger.Situation.IsPaused);
        Assert.Equal((LoadControlState.Steering, 4140m), (house.Load.Control, house.Load.RequestedPower));
        Assert.Equal(ControlTexts.DidNotStart, house.Load.ControlMessage);

        // Act: the next car.
        house.Charger.Situation = house.Charger.Situation with { IsPluggedIn = false };
        await house.RunAsync(5);
        house.Charger.Situation = house.Charger.Situation with { IsPluggedIn = true, WantsPower = true };
        await house.RunAsync(5);

        // Assert
        Assert.True(house.Charger.Situation.IsPaused);
    }

    [Fact]
    public async Task WhenAFullCarIsAsked_ThenItIsNoFailure()
    {
        // Arrange: it was full before the manager had a reason to pause it.
        await using var house = new ControlledHouse();
        house.Charger.Situation = house.Charger.Situation with { WantsPower = false };
        await house.RunAsync(60);

        // Act
        house.Production = 8000m;
        await house.RunAsync(60);

        // Assert
        Assert.DoesNotContain(house.Events, entry => entry.Kind == ControlEventKind.DidNotStart);
        Assert.DoesNotContain(house.Commands, command => command.Command == "Pause");
    }

    [Fact]
    public async Task WhenAStartMustWaitForALowerLimit_ThenAFallingSurplusDoesNotBeginTheWaitAgain()
    {
        // Arrange: paused before a current was sent, so it still has 16 A. Then the sun is enough, but less and less.
        await using var house = new ControlledHouse();
        house.Charger.Lag = TimeSpan.FromSeconds(90);
        house.Load.ReportingDelay = TimeSpan.FromMinutes(3);
        house.Load.Mode = FlexibleLoadMode.Off;
        await house.RunAsync(30);
        Assert.Equal("Pause", house.TakeCommands());
        house.Load.Mode = FlexibleLoadMode.Optimize;
        house.Production = 12_000m;
        house.Stepped = () =>
        {
            house.Production = Math.Max(4700m, house.Production - 500m);

            // That it draws nothing meanwhile does not mean that it is full.
            Assert.NotEqual(LoadReasonKind.DrawsLess, house.Load.ControlReason);
        };
        await house.RunUntilAsync(() => house.Load.ControlReason == LoadReasonKind.OnSurplus);
        var askedAt = house.Now;

        // Act
        await house.RunUntilAsync(() => !house.Charger.Situation.IsPaused);

        // Assert
        Assert.Equal("6 A, Resume", house.TakeCommands());
        Assert.InRange((house.Now - askedAt).TotalMinutes, 5, 7);
        Assert.DoesNotContain(house.Events, entry => entry.Kind == ControlEventKind.DidNotStart);
    }

    public enum VehicleStart
    {
        Never,
        Later
    }
}
