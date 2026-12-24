using System.Text.Json;
using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing;
using HomeBlaze.Energy.Tests.Testing.Graph;

namespace HomeBlaze.Energy.Tests.Loads.Chargers;

/// <summary>How Normal gives a charger back.</summary>
public class ChargerHandBackTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenNothingWasChanged_ThenNormalSendsNothing(bool isPausedByOwner)
    {
        // Arrange
        await using var car = new SteeredCharger();
        car.Charger.Situation = new ChargerSituation { IsPaused = isPausedByOwner, Current = 13 };
        await car.ApplyAsync(isPausedByOwner ? LoadSetpoint.Off : LoadSetpoint.OfPower(13 * SteeredCharger.Step));

        // Act
        await car.ApplyAsync(LoadSetpoint.Normal);

        // Assert
        Assert.Equal("", car.TakeCommands());
        Assert.Equal(LoadChanges.None, car.Saved);
    }

    [Fact]
    public async Task WhenTheCurrentWasChangedAndChargingPaused_ThenNormalResumesAndRestoresTheCurrentUntilTwoReadingsShowIt()
    {
        // Arrange
        await using var car = new SteeredCharger();
        await PauseWithLowerCurrentAsync(car, owner: 13);

        // Act
        await car.ApplyAsync(LoadSetpoint.Normal);
        await car.ApplyAsync(LoadSetpoint.Normal);
        var afterOneReading = car.Saved;
        await car.ApplyAsync(LoadSetpoint.Normal);

        // Assert
        Assert.Equal("Resume, 13 A", car.TakeCommands());
        Assert.Equal((false, 13), (car.Charger.Situation.IsPaused, car.Charger.Situation.Current));
        Assert.NotEqual(LoadChanges.None, afterOneReading);
        Assert.Equal(LoadChanges.None, car.Saved);
    }

    [Fact]
    public async Task WhenNormalIsOnlyBetweenTwoSetpoints_ThenTheOwnerCurrentIsNotLearnedAgain()
    {
        // Arrange: the charger shows the lower current of the manager for a long time after the next command.
        await using var car = new SteeredCharger(TimeSpan.FromMinutes(3));
        car.Charger.Lag = TimeSpan.FromSeconds(90);
        await car.AdvanceAsync(TimeSpan.FromMinutes(2));
        await car.TakeOverAsync();
        await car.ChargeAsync(6);
        await car.AdvanceAsync(TimeSpan.FromMinutes(5));

        // Act
        await car.ApplyAsync(LoadSetpoint.Normal);
        await car.ApplyAsync(LoadSetpoint.Normal);
        await car.ChargeAsync(8);

        // Assert
        Assert.Equal(16 * SteeredCharger.Step, car.Status.PowerModel!.MaximumPower);
        Assert.False(car.Status.IsLimitChangedByOthers);
    }

    [Fact]
    public async Task WhenAFailedCommandOverwritesANewCurrentOfTheOwnerLater_ThenAnOldReadingThatIsShownTwiceDoesNotEndTheHandBack()
    {
        // Arrange: the owner sets 7 A just before 13 A are sent, which fail but take effect half a minute later.
        await using var car = new SteeredCharger(TimeSpan.FromMinutes(3));
        car.Charger.Lag = TimeSpan.FromSeconds(90);
        await car.AdvanceAsync(TimeSpan.FromMinutes(2));
        await car.TakeOverAsync();
        await car.ChargeAsync(9);
        car.Charger.Situation = car.Charger.Situation with { Current = 7 };
        car.Charger.Respond = _ => CommandResult.FailedButDelayed;
        await car.FailAsync(LoadSetpoint.OfPower(13 * SteeredCharger.Step));
        car.Charger.Respond = _ => CommandResult.Accepted;
        await car.AdvanceAsync(TimeSpan.FromSeconds(30));
        car.Charger.RunDelayed();
        car.TakeCommands();

        // Act: the cloud shows the state from the time of the command, and once more after the reporting delay.
        await car.AdvanceAsync(TimeSpan.FromSeconds(60));
        await car.ApplyAsync(LoadSetpoint.Normal);
        Assert.Equal(7, car.Charger.ChargingCurrentLimit);
        await car.AdvanceAsync(TimeSpan.FromSeconds(90));
        car.Charger.Poll(showsLastOneAgain: true);
        await car.ApplyWithoutReadingAsync(LoadSetpoint.Normal);

        // Assert
        Assert.NotEqual(LoadChanges.None, car.Saved);
        for (var poll = 0; poll < 5; poll++)
        {
            await car.AdvanceAsync(TimeSpan.FromSeconds(90));
            await car.ApplyAsync(LoadSetpoint.Normal);
        }

        Assert.Equal(("7 A", 7, LoadChanges.None), (car.TakeCommands(), car.Charger.Situation.Current, car.Saved));
    }

    [Fact]
    public async Task WhenAnOldStateShowsTheFormerLimitOfTheOwnerTwice_ThenTheCarNeverGetsMoreThanTheNewOne()
    {
        // Arrange: the owner has lowered 16 A to 10 A.
        await using var car = new SteeredCharger(TimeSpan.FromMinutes(3));
        await car.TakeOverAsync();
        await car.ChargeAsync(16);
        await car.AdvanceAsync(TimeSpan.FromMinutes(5));
        car.Charger.Situation = car.Charger.Situation with { Current = 10 };
        await car.ChargeAsync(16);
        await car.ChargeAsync(16);

        // Act: the cloud shows 16 A again, also right after a command.
        for (var reading = 0; reading < 4; reading++)
        {
            car.Charger.Situation = car.Charger.Situation with { Current = 16 };
            await car.ChargeAsync(16);
            Assert.Equal(10 * SteeredCharger.Step, car.Status.PowerModel!.MaximumPower);
        }

        // Assert
        Assert.Equal("10 A", car.TakeCommands());
    }

    [Fact]
    public async Task WhenAnOldStateShowsTheFormerLimitBeforeAndAfterACommand_ThenItIsNotTakenForANewOne()
    {
        // Arrange: the owner has lowered 16 A to 10 A, an old state shows 16 A once, and the manager sends the new limit.
        await using var car = new SteeredCharger(TimeSpan.FromMinutes(3));
        await car.TakeOverAsync();
        await car.ChargeAsync(16);
        await car.AdvanceAsync(TimeSpan.FromMinutes(5));
        car.Charger.Situation = car.Charger.Situation with { Current = 10 };
        await car.ChargeAsync(16);
        await car.ChargeAsync(16);
        car.Charger.Situation = car.Charger.Situation with { Current = 16 };
        await car.ChargeAsync(16);
        Assert.Equal("10 A", car.TakeCommands());

        // Act: after an interruption, the cloud shows it once more.
        await car.AdvanceAsync(TimeSpan.FromMinutes(5));
        car.Charger.Situation = car.Charger.Situation with { Current = 16 };
        await car.ChargeAsync(16);
        car.Charger.Situation = car.Charger.Situation with { Current = 10 };
        await car.ChargeAsync(16);
        await car.ChargeAsync(16);

        // Assert
        Assert.Equal(string.Empty, car.TakeCommands());
        Assert.Equal(10 * SteeredCharger.Step, car.Status.PowerModel!.MaximumPower);
    }

    [Fact]
    public async Task WhenTheOwnerHasJustGoneBackToAFormerLimit_ThenTheHandBackDoesNotOverwriteIt()
    {
        // Arrange: the owner has raised 10 A to 13 A while the car was steered.
        await using var car = new SteeredCharger();
        car.Charger.Situation = new ChargerSituation { Current = 10 };
        await car.TakeOverAsync();
        await car.ChargeAsync(10);
        await car.ChargeAsync(6);
        car.Charger.Situation = car.Charger.Situation with { Current = 13 };
        await car.ChargeAsync(6);
        await car.ChargeAsync(6);
        Assert.Equal("6 A, 6 A", car.TakeCommands());

        // Act: only one reading has shown that he has lowered it again.
        car.Charger.Situation = car.Charger.Situation with { Current = 10 };
        for (var call = 0; call < 3; call++)
        {
            await car.ApplyAsync(LoadSetpoint.Normal);
        }

        // Assert
        Assert.Equal((string.Empty, 10), (car.TakeCommands(), car.Charger.Situation.Current));
        Assert.Equal(LoadChanges.None, car.Saved);
    }

    [Fact]
    public async Task WhenThePauseTakesEffectAtTheEndOfASlowCall_ThenItIsNotTakenForAPauseOfTheOwner()
    {
        // Arrange: the cloud answers after 100 s, and shows the state from 90 s ago.
        await using var car = new SteeredCharger(TimeSpan.FromMinutes(2));
        await car.AdvanceAsync(TimeSpan.FromMinutes(5));
        await car.TakeOverAsync();
        await car.ChargeAsync(16);
        car.Charger.Lag = TimeSpan.FromSeconds(90);
        car.Charger.Answer = () => car.AdvanceAsync(TimeSpan.FromSeconds(100));
        await car.ApplyAsync(LoadSetpoint.Off);
        car.Charger.Answer = () => Task.CompletedTask;

        // Act: readings every 20 s.
        for (var reading = 0; reading < 10; reading++)
        {
            await car.AdvanceAsync(TimeSpan.FromSeconds(19));
            await car.ApplyAsync(LoadSetpoint.Off);
        }

        var isSwitchedOffByOthers = car.Status.IsSwitchedOffByOthers;
        await car.ApplyAsync(LoadSetpoint.Normal);

        // Assert
        Assert.False(isSwitchedOffByOthers);
        Assert.Equal(("Pause, Resume", false), (car.TakeCommands(), car.Charger.Situation.IsPaused));
    }

    [Fact]
    public async Task WhenEveryCommandFailsButTakesEffect_ThenTheHandBackStillEnds()
    {
        // Arrange
        await using var car = new SteeredCharger(TimeSpan.FromMinutes(3));
        await car.AdvanceAsync(TimeSpan.FromMinutes(5));
        await car.TakeOverAsync();
        await car.ChargeAsync(16);
        await car.ChargeAsync(6);
        await car.ApplyAsync(LoadSetpoint.Off);
        Assert.Equal("6 A, Pause", car.TakeCommands());
        car.Charger.Respond = _ => CommandResult.FailedButDelayed;

        // Act: the same command is repeated as long as no reading is late enough after the first one.
        for (var step = 0; step < 16; step++)
        {
            await car.AdvanceAsync(TimeSpan.FromSeconds(30));
            car.Charger.RunDelayed();
            await Record.ExceptionAsync(() => car.ApplyAsync(LoadSetpoint.Normal));
        }

        // Assert
        Assert.Equal(LoadChanges.None, car.Saved);
        Assert.Equal((false, 16), (car.Charger.Situation.IsPaused, car.Charger.Situation.Current));
    }

    [Fact]
    public async Task WhenTheOwnerChangesTheMaximumCurrent_ThenItIsReportedAndNeverExceededAndRestored()
    {
        // Arrange
        await using var car = new SteeredCharger();
        await car.TakeOverAsync();
        await car.ChargeAsync(8);
        car.Charger.Situation = car.Charger.Situation with { Current = 11 };
        car.TakeCommands();

        // Act: the first reading with the new current only stops the commands.
        await car.ChargeAsync(8);
        var uncertain = (car.TakeCommands(), car.Status.IsLimitChangedByOthers);
        await car.ChargeAsync(16);
        await car.ChargeAsync(9);
        await car.ApplyAsync(LoadSetpoint.Normal);

        // Assert
        Assert.Equal(("", false), uncertain);
        Assert.True(car.Status.IsLimitChangedByOthers);
        Assert.Equal("9 A, 11 A", car.TakeCommands());
    }

    [Fact]
    public async Task WhenTheOwnerSetsACurrentThatWasSentBefore_ThenTheOneFromTheTakeOverIsRestored()
    {
        // Arrange: nobody can tell whether it is the result of a command.
        await using var car = new SteeredCharger();
        await car.TakeOverAsync();
        await car.ChargeAsync(8);
        await car.ChargeAsync(10);
        car.Charger.Situation = car.Charger.Situation with { Current = 8 };

        // Act
        await car.ApplyAsync(LoadSetpoint.Normal);

        // Assert
        Assert.Equal(16, car.Charger.Situation.Current);
    }

    [Fact]
    public async Task WhenAnOldReadingShowsAnotherCurrentOnce_ThenItIsNotTheOneOfTheOwner()
    {
        // Arrange
        await using var car = new SteeredCharger();
        await car.TakeOverAsync();
        await car.ChargeAsync(8);
        await car.PollAsync();

        // Act
        car.Charger.ChargingCurrentLimit = 13m;
        await car.ApplyWithoutReadingAsync(LoadSetpoint.Normal);
        await car.ApplyAsync(LoadSetpoint.Normal);

        // Assert
        Assert.Equal(16, car.Charger.Situation.Current);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAnOldReadingShowsTheOwnersSettingsOnce_ThenTheChargerIsStillGivenBack(bool isSwitchedOff)
    {
        // Arrange
        await using var car = new SteeredCharger();
        await car.TakeOverAsync();
        await car.ChargeAsync(6);
        await car.ApplyAsync(isSwitchedOff ? LoadSetpoint.Off : LoadSetpoint.OfPower(6 * SteeredCharger.Step));
        await car.PollAsync();
        car.TakeCommands();

        // Act: it is from before the pause and the lower current.
        await ShowAsync(car, isPaused: false, current: 16);
        await car.ApplyWithoutReadingAsync(LoadSetpoint.Normal);
        var commands = car.TakeCommands();
        await car.ApplyAsync(LoadSetpoint.Normal);

        // Assert
        Assert.Equal("", commands);
        Assert.Equal((false, 16), (car.Charger.Situation.IsPaused, car.Charger.Situation.Current));
    }

    [Fact]
    public async Task WhenReadingsFromBeforeTheTakeOverArrive_ThenTheyDoNotReplaceTheCurrentOfTheOwner()
    {
        // Arrange: the owner has changed 13 A to 16 A just before.
        await using var car = new SteeredCharger(TimeSpan.FromMinutes(2));
        await car.TakeOverAsync();
        await car.ChargeAsync(8);

        // Act
        for (var reading = 0; reading < 3; reading++)
        {
            await ShowAsync(car, isPaused: false, current: 13);
            await car.ApplyWithoutReadingAsync(LoadSetpoint.OfPower(9 * SteeredCharger.Step));
        }

        // Assert
        Assert.False(car.Status.IsLimitChangedByOthers);
        Assert.Equal(16 * SteeredCharger.Step, car.Status.PowerModel!.MaximumPower);
    }

    [Fact]
    public async Task WhenSomebodyElsePausesTheCar_ThenItIsReportedAndNormalDoesNotResumeIt()
    {
        // Arrange
        await using var car = new SteeredCharger();
        await car.TakeOverAsync();
        await car.ChargeAsync(8);
        await car.ApplyAsync(LoadSetpoint.Off);
        await car.PollAsync();
        var isOwnPause = car.Status.IsSwitchedOffByOthers;
        await car.ChargeAsync(8);
        await car.ChargeAsync(8);
        await car.ChargeAsync(8);

        // Act
        car.Charger.Situation = car.Charger.Situation with { IsPaused = true };
        await car.PollAsync();
        var isPauseOfOthers = car.Status.IsSwitchedOffByOthers;
        car.TakeCommands();
        await car.ApplyAsync(LoadSetpoint.Normal);

        // Assert
        Assert.Equal((false, true), (isOwnPause, isPauseOfOthers));
        Assert.Equal("16 A", car.TakeCommands());
        Assert.True(car.Charger.Situation.IsPaused);
    }

    [Theory]
    [InlineData(CommandResult.FailedButDelayed)]
    [InlineData(CommandResult.Failed)]
    public async Task WhenAPauseFailed_ThenNormalResumesAlthoughTheCarSeemsToCharge(CommandResult result)
    {
        // Arrange
        await using var car = new SteeredCharger(TimeSpan.FromMinutes(2));
        car.Charger.Respond = _ => result;
        await car.FailAsync(LoadSetpoint.Off);
        car.Charger.Respond = _ => CommandResult.Accepted;

        // Act
        await car.ApplyAsync(LoadSetpoint.Normal);

        // Assert
        Assert.Equal("Pause, Resume", car.TakeCommands());
        Assert.False(car.Charger.Situation.IsPaused);
        Assert.NotEqual(LoadChanges.None, car.Saved);
    }

    [Theory]
    [InlineData("Resume")]
    [InlineData("16 A")]
    public async Task WhenOneStepFails_ThenTheOtherOneIsDone(string failing)
    {
        // Arrange
        await using var car = new SteeredCharger();
        await PauseWithLowerCurrentAsync(car, owner: 16);
        car.Charger.Respond = command => command == failing ? CommandResult.Failed : CommandResult.Accepted;

        // Act
        var exception = await car.FailAsync(LoadSetpoint.Normal);

        // Assert
        Assert.Equal("Resume, 16 A", car.TakeCommands());
        Assert.Contains(failing, exception.Message);
        Assert.Equal((failing == "Resume", failing == "Resume" ? 16 : 6), (car.Charger.Situation.IsPaused, car.Charger.Situation.Current));
    }

    [Fact]
    public async Task WhenBothStepsFail_ThenBothErrorsAreThrown()
    {
        // Arrange
        await using var car = new SteeredCharger();
        await PauseWithLowerCurrentAsync(car, owner: 16);
        car.Charger.Respond = _ => CommandResult.Failed;

        // Act
        var exception = await car.FailAsync(LoadSetpoint.Normal);

        // Assert
        Assert.Contains("Resume failed", exception.Message);
        Assert.Contains("16 A failed", exception.Message);
        Assert.Equal(2, Assert.IsType<AggregateException>(exception.InnerException).InnerExceptions.Count);
    }

    [Fact]
    public async Task WhenSavingFails_ThenNormalStillGivesTheChargerBack()
    {
        // Arrange
        await using var car = new SteeredCharger();
        await PauseWithLowerCurrentAsync(car, owner: 16);
        car.Saving = _ => throw new IOException("The disk is full.");

        // Act
        var exception = await car.FailAsync(LoadSetpoint.Normal);

        // Assert
        Assert.Contains("disk is full", exception.Message);
        Assert.Equal((false, 16), (car.Charger.Situation.IsPaused, car.Charger.Situation.Current));
    }

    [Fact]
    public async Task WhenNormalIsCanceled_ThenItStops()
    {
        // Arrange
        await using var car = new SteeredCharger();
        await PauseWithLowerCurrentAsync(car, owner: 16);
        using var cancellation = new CancellationTokenSource();
        car.Saving = _ => cancellation.Token.ThrowIfCancellationRequested();
        await cancellation.CancelAsync();

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => car.ApplyAsync(LoadSetpoint.Normal, cancellation.Token));
        Assert.Equal("", car.TakeCommands());
    }

    [Theory]
    [InlineData(VehicleChargerControlStatus.SelfControlled)]
    [InlineData(VehicleChargerControlStatus.Updating)]
    [InlineData(VehicleChargerControlStatus.Error)]
    [InlineData(null)]
    public async Task WhenThePausedChargerCannotBeSteeredAnymore_ThenNormalStillGivesItBack(VehicleChargerControlStatus? status)
    {
        // Arrange
        await using var car = new SteeredCharger();
        await PauseWithLowerCurrentAsync(car, owner: 16);
        car.Charger.Situation = car.Charger.Situation with { Status = status };

        // Act
        await car.ApplyAsync(LoadSetpoint.Normal);

        // Assert
        Assert.Equal("Resume, 16 A", car.TakeCommands());
        Assert.Equal((false, 16), (car.Charger.Situation.IsPaused, car.Charger.Situation.Current));
    }

    [Fact]
    public async Task WhenAPausedChargerIsLocked_ThenNormalTriesUntilItIsUnlocked()
    {
        // Arrange
        await using var car = new SteeredCharger();
        await PauseWithLowerCurrentAsync(car, owner: 16);
        car.Charger.Situation = car.Charger.Situation with { Status = VehicleChargerControlStatus.Locked };
        await car.FailAsync(LoadSetpoint.Normal);
        await car.FailAsync(LoadSetpoint.Normal);

        // Act
        car.Charger.Situation = car.Charger.Situation with { Status = VehicleChargerControlStatus.Available };
        await car.ApplyAsync(LoadSetpoint.Normal);

        // Assert
        Assert.Equal("Resume, 16 A, Resume, 16 A, Resume, 16 A", car.TakeCommands());
        Assert.Equal((false, 16), (car.Charger.Situation.IsPaused, car.Charger.Situation.Current));
    }

    [Fact]
    public async Task WhenTheChargerIsOffline_ThenNormalSendsNothingAndKeepsTheChanges()
    {
        // Arrange
        await using var car = new SteeredCharger();
        await PauseWithLowerCurrentAsync(car, owner: 16);
        car.Charger.Situation = car.Charger.Situation with { IsOffline = true };

        // Act
        await car.FailAsync(LoadSetpoint.Normal);

        // Assert
        Assert.Equal("", car.TakeCommands());
        Assert.NotEqual(LoadChanges.None, car.Saved);
    }

    [Fact]
    public async Task WhenTheLastReadingFailed_ThenNormalStillSendsTheCommands()
    {
        // Arrange: the cloud can be reachable again although the charger is not read yet.
        await using var car = new SteeredCharger();
        await PauseWithLowerCurrentAsync(car, owner: 16);
        car.Charger.IsConnected = false;

        // Act
        await car.ApplyWithoutReadingAsync(LoadSetpoint.Normal);

        // Assert
        Assert.Equal((false, 16), (car.Charger.Situation.IsPaused, car.Charger.Situation.Current));
    }

    [Fact]
    public async Task WhenTheCarThatWasPausedHasLeft_ThenTheChargerIsNotResumed()
    {
        // Arrange
        await using var car = new SteeredCharger();
        await PauseWithLowerCurrentAsync(car, owner: 16);
        car.Charger.Situation = car.Charger.Situation with { IsPluggedIn = false, IsPaused = false };

        // Act
        await car.ApplyAsync(LoadSetpoint.Normal);
        await car.ApplyAsync(LoadSetpoint.Normal);
        await car.ApplyAsync(LoadSetpoint.Normal);

        // Assert
        Assert.Equal("16 A", car.TakeCommands());
        Assert.Equal(LoadChanges.None, car.Saved);
    }

    [Fact]
    public async Task WhenTheInstallationAllowsLessThanBefore_ThenNormalSetsTheMostItAllows()
    {
        // Arrange
        await using var car = new SteeredCharger();
        await car.TakeOverAsync();
        await car.ChargeAsync(6);
        car.Charger.MaximumChargingCurrentLimit = 10m;

        // Act
        await car.ApplyAsync(LoadSetpoint.Normal);
        await car.ApplyAsync(LoadSetpoint.Normal);
        await car.ApplyAsync(LoadSetpoint.Normal);

        // Assert
        Assert.Equal("6 A, 10 A", car.TakeCommands());
        Assert.Equal(LoadChanges.None, car.Saved);
    }

    [Fact]
    public async Task WhenTheClockIsSetBack_ThenTheChargerIsStillGivenBack()
    {
        // Arrange: the saved times are an hour ahead.
        await using var car = new SteeredCharger();
        await PauseWithLowerCurrentAsync(car, owner: 16);
        var ahead = car.Now.AddHours(1).ToString("yyyy-MM-ddTHH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        var saved = System.Text.RegularExpressions.Regex.Replace(car.Saved.Data, "\"(first|last)SentAt\":\"[^+]*", $"\"$1SentAt\":\"{ahead}");
        Assert.NotEqual(car.Saved.Data, saved);
        car.Saved = new LoadChanges(saved);

        // Act
        for (var call = 0; call < 4; call++)
        {
            await car.ApplyAsync(LoadSetpoint.Normal);
        }

        // Assert
        Assert.Equal(LoadChanges.None, car.Saved);
    }

    [Fact]
    public async Task WhenTheHostWasRestarted_ThenTheSavedChangesAreEnoughToGiveTheChargerBack()
    {
        // Arrange
        await using var car = new SteeredCharger();
        await PauseWithLowerCurrentAsync(car, owner: 16);
        var file = JsonSerializer.Serialize(car.Saved);
        car.Restart();

        // Act
        car.Saved = JsonSerializer.Deserialize<LoadChanges>(file)!;
        await car.ApplyAsync(LoadSetpoint.Normal);

        // Assert
        Assert.Equal((false, 16), (car.Charger.Situation.IsPaused, car.Charger.Situation.Current));
    }

    // A second later, the cloud shows a state that is not the real one.
    private static async Task ShowAsync(SteeredCharger car, bool isPaused, int current)
    {
        await car.AdvanceAsync(TimeSpan.FromSeconds(1));
        (car.Charger.IsPaused, car.Charger.IsCharging, car.Charger.ChargingCurrentLimit) = (isPaused, !isPaused, current);
        car.Charger.LastUpdated = car.Now;
    }

    private static async Task PauseWithLowerCurrentAsync(SteeredCharger car, int owner)
    {
        car.Charger.Situation = new ChargerSituation { Current = owner };
        await car.TakeOverAsync();
        await car.ChargeAsync(6);
        await car.ApplyAsync(LoadSetpoint.Off);
        Assert.Equal("6 A, Pause", car.TakeCommands());
    }
}
