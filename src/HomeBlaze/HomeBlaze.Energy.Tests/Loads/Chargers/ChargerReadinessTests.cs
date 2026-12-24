using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Loads.Chargers;

/// <summary>What a load reports about its charger.</summary>
public class ChargerReadinessTests
{
    [Fact]
    public async Task WhenACarCharges_ThenTheLoadIsReadyAndReportsIt()
    {
        // Arrange
        await using var car = new SteeredCharger();
        car.Charger.ChargingPower = 10900m;
        car.Charger.ChargeLevel = 0.4m;

        // Act
        var load = car.Load;

        // Assert
        Assert.Equal((true, null, 0.4m), (load.IsReady, load.StatusReason, load.FillLevel));
        Assert.Equal(new LoadControlStatus(new ContinuousPowerModel(4140m, 11040m, 690m, 3), IsSwitchedOffByOthers: false, IsLimitChangedByOthers: false, IsSwitchedOff: false), car.Status);
    }

    [Theory]
    [InlineData(VehicleChargerControlStatus.Available, true, null)]
    [InlineData(VehicleChargerControlStatus.SelfControlled, false, "controls charging itself")]
    [InlineData(VehicleChargerControlStatus.Locked, false, "locked")]
    [InlineData(VehicleChargerControlStatus.Updating, false, "update")]
    [InlineData(VehicleChargerControlStatus.Error, false, "error")]
    public async Task WhenTheChargerReportsItsStatus_ThenTheLoadIsReadyOrSaysWhyNot(VehicleChargerControlStatus status, bool isReady, string? reason)
    {
        // Arrange
        await using var car = new SteeredCharger();

        // Act
        car.Charger.ControlStatus = status;

        // Assert
        Assert.Equal(isReady, car.Load.IsReady);
        AssertReason(reason, car.Load.StatusReason);
    }

    [Fact]
    public async Task WhenTheInstallationLeavesNoPower_ThenTheLoadIsReadyAndSaysWhyTheCarWaits()
    {
        // Arrange
        await using var car = new SteeredCharger();

        // Act
        car.Charger.IsWaitingForPower = true;

        // Assert
        Assert.True(car.Load.IsReady);
        AssertReason("no power left", car.Load.StatusReason);
    }

    [Fact]
    public async Task WhenNoCarIsPluggedIn_ThenTheLoadIsNotReadyAtOnce()
    {
        // Arrange
        await using var car = new SteeredCharger();
        Assert.True(car.Load.IsReady);

        // Act
        car.Charger.IsPluggedIn = false;

        // Assert
        Assert.False(car.Load.IsReady);
        AssertReason("No car", car.Load.StatusReason);
    }

    [Theory]
    [InlineData("disconnected")]
    [InlineData("offline")]
    [InlineData("pause unknown")]
    [InlineData("current unknown")]
    [InlineData("time unknown")]
    public async Task WhenTheStateIsMissing_ThenTheLoadIsReadyForThreeMoreMinutes(string problem)
    {
        // Arrange
        await using var car = new SteeredCharger();
        Assert.True(car.Load.IsReady);
        car.Charger.IsConnected = problem != "disconnected";
        car.Charger.IsPluggedIn = problem == "offline" ? null : true;
        car.Charger.IsPaused = problem == "pause unknown" ? null : false;
        car.Charger.ChargingCurrentLimit = problem == "current unknown" ? null : 16m;
        car.Charger.LastUpdated = problem == "time unknown" ? null : car.Now;

        // Act
        await car.AdvanceAsync(TimeSpan.FromMinutes(3) - TimeSpan.FromSeconds(1));
        var early = (car.Load.IsReady, HasReason: car.Load.StatusReason is not null);
        await car.AdvanceAsync(TimeSpan.FromSeconds(1));

        // Assert
        Assert.Equal((true, true), early);
        Assert.False(car.Load.IsReady);
    }

    [Fact]
    public async Task WhenTheChargerIsReadSeldom_ThenTheLoadIsReadyForItsReportingDelay()
    {
        // Arrange
        await using var car = new SteeredCharger(reportingDelay: TimeSpan.FromMinutes(10));
        Assert.True(car.Load.IsReady);
        car.Charger.IsConnected = false;

        // Act
        await car.AdvanceAsync(TimeSpan.FromMinutes(11) - TimeSpan.FromSeconds(1));
        var early = car.Load.IsReady;
        await car.AdvanceAsync(TimeSpan.FromSeconds(1));

        // Assert
        Assert.True(early);
        Assert.False(car.Load.IsReady);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenTheLoadWasNotReadyBeforeTheStateWentMissing_ThenItStaysNotReady(bool wasRead)
    {
        // Arrange
        await using var car = new SteeredCharger();
        car.Charger.IsPluggedIn = false;
        Assert.True(!wasRead || !car.Load.IsReady);

        // Act
        car.Charger.IsPluggedIn = null;

        // Assert
        Assert.False(car.Load.IsReady);
    }

    [Fact]
    public async Task WhenTheSettingsAreSavedDuringAShortDrop_ThenTheLoadStaysReady()
    {
        // Arrange
        await using var car = new SteeredCharger();
        Assert.True(car.Load.IsReady);
        car.Charger.IsConnected = false;

        // Act
        car.Manager.Loads = new Dictionary<string, FlexibleLoadAdapter> { ["Car"] = new ChargerLoad { ChargerPath = "/Car" } };

        // Assert
        Assert.True(car.Manager.Loads["Car"].FindLoad().IsReady);
    }

    [Theory]
    [InlineData("/Charger", "does not support control")]
    [InlineData("/Unknown", "not found")]
    [InlineData(null, "not found")]
    public async Task WhenTheChargerCannotBeControlled_ThenTheLoadSaysSoAndFails(string? path, string reason)
    {
        // Arrange: the charger at this path only reports its state.
        await using var car = new SteeredCharger();

        // Act
        car.Settings.ChargerPath = path;

        // Assert
        Assert.False(car.Load.IsReady);
        AssertReason(reason, car.Load.StatusReason);
        await car.FailAsync(LoadSetpoint.Off);
        await car.ApplyAsync(LoadSetpoint.Normal);
    }

    [Fact]
    public async Task WhenASettingIsInvalid_ThenThePowerModelIsUnknown()
    {
        // Arrange
        await using var car = new SteeredCharger();

        // Act
        car.Settings.MaximumCurrent = 5m;

        // Assert
        Assert.Null(car.Status.PowerModel);
        await car.FailAsync(LoadSetpoint.OfPower(4140m));
        Assert.Equal("", car.TakeCommands());
    }

    private static void AssertReason(string? expected, string? actual)
    {
        if (expected is null)
        {
            Assert.Null(actual);
        }
        else
        {
            Assert.Contains(expected, actual, StringComparison.Ordinal);
        }
    }
}
