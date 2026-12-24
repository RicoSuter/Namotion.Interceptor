using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing;
using HomeBlaze.Energy.Tests.Testing.Graph;

namespace HomeBlaze.Energy.Tests.Loads.Chargers;

/// <summary>Which commands a setpoint sends to a charger that can be steered.</summary>
public class ChargerSetpointTests
{
    [Theory]
    [InlineData(16, 10, "10 A")]
    [InlineData(10, 10, "")]
    [InlineData(10, 16, "")]
    public async Task WhenPowerIsAskedForACarThatCharges_ThenItsCurrentIsSetButNeverAboveTheOneOfTheOwner(int owner, int asked, string expected)
    {
        // Arrange
        await using var car = new SteeredCharger();
        car.Charger.Situation = new ChargerSituation { Current = owner };
        await car.TakeOverAsync();

        // Act
        await car.ChargeAsync(asked);
        var first = car.TakeCommands();
        await car.ChargeAsync(asked);

        // Assert
        Assert.Equal(expected, first);
        Assert.Equal("", car.TakeCommands());
    }

    [Fact]
    public async Task WhenTheSettingAllowsMoreThanTheOwner_ThenItIsUsed()
    {
        // Arrange
        await using var car = new SteeredCharger();
        car.Charger.Situation = new ChargerSituation { Current = 10 };
        car.Settings.MaximumCurrent = 14m;
        await car.TakeOverAsync();

        // Act
        await car.ChargeAsync(16);
        await car.ApplyAsync(LoadSetpoint.Normal);

        // Assert
        Assert.Equal("14 A, 10 A", car.TakeCommands());
    }

    [Fact]
    public async Task WhenAPausedCarMustChargeWithLess_ThenItIsResumedOnlyAfterTheChargerShowsTheLowerCurrent()
    {
        // Arrange
        await using var car = new SteeredCharger();
        car.Charger.Situation = new ChargerSituation { IsPaused = true };
        await car.TakeOverAsync();

        // Act
        await car.ChargeAsync(10);
        await car.ChargeAsync(10);
        var first = car.TakeCommands();
        await car.ChargeAsync(10);

        // Assert: the first reading can be an old state that is shown once more.
        Assert.Equal(("10 A", "Resume"), (first, car.TakeCommands()));
        Assert.Equal((false, 10), (car.Charger.Situation.IsPaused, car.Charger.Situation.Current));
    }

    [Fact]
    public async Task WhenTheReadingIsTooOld_ThenThePausedCarWaitsAndAChangedSetpointDoesNotDelayItFurther()
    {
        // Arrange
        await using var car = new SteeredCharger(TimeSpan.FromMinutes(2));
        car.Charger.Situation = new ChargerSituation { IsPaused = true };
        await car.TakeOverAsync();
        await car.ChargeAsync(8);

        // Act
        await car.AdvanceAsync(TimeSpan.FromMinutes(1));
        await car.ChargeAsync(10);
        var early = car.TakeCommands();
        await car.AdvanceAsync(TimeSpan.FromMinutes(1));
        await car.ChargeAsync(10);
        await car.ChargeAsync(10);

        // Assert
        Assert.Equal(("8 A", "Resume, 10 A"), (early, car.TakeCommands()));
    }

    [Fact]
    public async Task WhenAPausedCarMayChargeWithMore_ThenItIsResumedBeforeTheCurrentIsRaised()
    {
        // Arrange
        await using var car = new SteeredCharger();
        await car.TakeOverAsync();
        await car.ChargeAsync(8);
        await car.ApplyAsync(LoadSetpoint.Off);
        car.TakeCommands();

        // Act
        await car.ChargeAsync(10);

        // Assert
        Assert.Equal("Resume, 10 A", car.TakeCommands());
    }

    [Theory]
    [InlineData(3, 4140, 6)]
    [InlineData(3, 4829, 6)]
    [InlineData(3, 4830, 7)]
    [InlineData(3, 100, 6)]
    [InlineData(2, 4830, 7)]
    [InlineData(1, 1380, 6)]
    [InlineData(1, 3449, 14)]
    [InlineData(null, 4830, 7)]
    public async Task WhenPowerIsAsked_ThenItIsRoundedDownToWholeAmperesAtTheCurrentPhases(int? phases, int power, int expected)
    {
        // Arrange: unknown phases and two count as three.
        await using var car = new SteeredCharger();
        car.Charger.ChargingPhases = phases;
        await car.TakeOverAsync();

        // Act
        await car.ApplyAsync(LoadSetpoint.OfPower(power));

        // Assert
        Assert.Equal($"{expected} A", car.TakeCommands());
    }

    [Fact]
    public async Task WhenAnotherCarIsPluggedIn_ThenThePhasesOfTheLastOneAreForgotten()
    {
        // Arrange
        await using var car = new SteeredCharger();
        car.Charger.ChargingPhases = 1;
        var first = car.Status.PowerModel!.Phases;
        car.Charger.IsPluggedIn = null;
        car.Charger.ChargingPhases = null;
        var offline = car.Status.PowerModel.Phases;

        // Act
        car.Charger.IsPluggedIn = false;
        _ = car.Status;
        car.Charger.IsPluggedIn = true;

        // Assert
        Assert.Equal((1, 1, 3), (first, offline, car.Status.PowerModel.Phases));
    }

    [Theory]
    [InlineData(null, 16, 13, 13)]
    [InlineData(12.0, 16, 13, 12)]
    [InlineData(12.9, 16, 10, 12)]
    [InlineData(32.0, 16, 13, 16)]
    [InlineData(null, null, 13, 13)]
    [InlineData(null, 10, 13, 10)]
    public async Task WhenThePowersAreAsked_ThenTheMaximumIsTheOneOfTheSettingOrTheOwner(double? setting, int? available, int owner, int expected)
    {
        // Arrange
        await using var car = new SteeredCharger();
        car.Settings.MaximumCurrent = (decimal?)setting;
        car.Charger.MaximumChargingCurrentLimit = available;
        car.Charger.Situation = new ChargerSituation { Current = owner };
        await car.PollAsync();

        // Act
        var model = car.Status.PowerModel;

        // Assert
        Assert.Equal(new ContinuousPowerModel(4140m, expected * SteeredCharger.Step, SteeredCharger.Step, 3), model);
    }

    [Fact]
    public async Task WhenTheCurrentWasLowered_ThenTheMaximumOfThePowersStays()
    {
        // Arrange
        await using var car = new SteeredCharger();
        await car.TakeOverAsync();
        await car.ChargeAsync(6);

        // Act
        await car.PollAsync();

        // Assert
        Assert.Equal((6m, 16 * SteeredCharger.Step), (car.Charger.ChargingCurrentLimit, car.Status.PowerModel!.MaximumPower));
    }

    [Fact]
    public async Task WhenOffIsAsked_ThenChargingIsPausedOnce()
    {
        // Arrange
        await using var car = new SteeredCharger();

        // Act
        await car.ApplyAsync(LoadSetpoint.Off);
        await car.ApplyAsync(LoadSetpoint.Off);

        // Assert
        Assert.Equal("Pause", car.TakeCommands());
    }

    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "Pause")]
    public async Task WhenOffIsAskedForACarThatDrawsNothing_ThenOnlyOneThatWaitsForPowerIsPaused(bool isWaitingForPower, string expected)
    {
        // Arrange
        await using var car = new SteeredCharger();
        car.Charger.Situation = new ChargerSituation { IsWaitingForPower = isWaitingForPower, WantsPower = false };

        // Act
        await car.ApplyAsync(LoadSetpoint.Off);

        // Assert
        Assert.Equal(expected, car.TakeCommands());
    }

    [Fact]
    public async Task WhenNoCarIsPluggedIn_ThenOffAndPowerSendNothing()
    {
        // Arrange
        await using var car = new SteeredCharger();
        car.Charger.Situation = new ChargerSituation { IsPluggedIn = false };

        // Act
        await car.ApplyAsync(LoadSetpoint.Off);
        await car.ChargeAsync(10);
        await car.ChargeAsync(10);

        // Assert
        Assert.Equal("", car.TakeCommands());
        Assert.Equal(LoadChanges.None, car.Saved);
    }

    [Theory]
    [InlineData(VehicleChargerControlStatus.SelfControlled)]
    [InlineData(VehicleChargerControlStatus.Locked)]
    [InlineData(VehicleChargerControlStatus.Updating)]
    [InlineData(VehicleChargerControlStatus.Error)]
    [InlineData(null)]
    public async Task WhenTheChargerCannotFollowCommands_ThenOffAndPowerFailWithTheReasonAndSendNothing(VehicleChargerControlStatus? status)
    {
        // Arrange
        await using var car = new SteeredCharger();
        car.Charger.Situation = new ChargerSituation { Status = status };

        // Act
        var off = await car.FailAsync(LoadSetpoint.Off);
        var power = await car.FailAsync(LoadSetpoint.OfPower(6900m));

        // Assert
        Assert.Equal((car.Load.StatusReason, car.Load.StatusReason), (off.Message, power.Message));
        Assert.Equal("", car.TakeCommands());
        Assert.Equal(LoadChanges.None, car.Saved);
    }

    [Fact]
    public async Task WhenTheCloudCannotBeReached_ThenOffAndPowerFailAndSendNothing()
    {
        // Arrange: the charger still reports the last known values.
        await using var car = new SteeredCharger();
        car.Charger.IsReachable = false;

        // Act
        await car.FailAsync(LoadSetpoint.Off);
        await car.FailAsync(LoadSetpoint.OfPower(6900m));

        // Assert
        Assert.Equal("", car.TakeCommands());
    }

    [Theory]
    [InlineData(CommandResult.Failed)]
    [InlineData(CommandResult.FailedButDelayed)]
    [InlineData(CommandResult.AcceptedButLost)]
    public async Task WhenACommandDoesNotWork_ThenItIsSentAgain(CommandResult result)
    {
        // Arrange
        await using var car = new SteeredCharger();
        await car.TakeOverAsync();
        car.Charger.Respond = _ => result;
        _ = await Record.ExceptionAsync(() => car.ChargeAsync(10));
        _ = await Record.ExceptionAsync(() => car.ApplyAsync(LoadSetpoint.Off));
        car.Charger.Respond = _ => CommandResult.Accepted;
        car.TakeCommands();

        // Act
        await car.ApplyAsync(LoadSetpoint.Off);
        await car.ChargeAsync(10);
        await car.ChargeAsync(10);
        await car.ChargeAsync(10);

        // Assert
        Assert.Equal((false, 10), (car.Charger.Situation.IsPaused, car.Charger.Situation.Current));
        Assert.StartsWith("Pause, ", car.TakeCommands());
    }

    [Fact]
    public async Task WhenSavingFails_ThenOffAndPowerSendNothing()
    {
        // Arrange
        await using var car = new SteeredCharger();
        await car.TakeOverAsync();
        car.Saving = _ => throw new IOException("The disk is full.");

        // Act & Assert
        await Assert.ThrowsAsync<IOException>(() => car.ApplyAsync(LoadSetpoint.Off));
        await Assert.ThrowsAsync<IOException>(() => car.ChargeAsync(10));
        Assert.Equal("", car.TakeCommands());
    }
}
