using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Vehicles;
using HomeBlaze.Energy.Tests.Testing.Graph;
using Namotion.Interceptor.Tracking.Parent;

namespace HomeBlaze.Energy.Tests.Loads.Vehicles;

/// <summary>
/// The real level of the car at a charger. A car of 60 kWh is plugged in from 07:00 to 19:00 and gets 11.04 kWh, or 16.56 points, until 08:00.
/// </summary>
public class VehicleStatusTests
{
    private readonly TestReportingVehicle _small = new();
    private readonly TestReportingVehicle _large = new();

    [Theory]
    [InlineData(7.5, 0.4, 0.4828, 5520)] // half of the charging came after it
    [InlineData(9, 0.4, 0.4, 0)]
    [InlineData(2, 0.4, 0.5656, 11040)] // before the plug in
    public async Task WhenACarIsPluggedIn_ThenItsLevelIsEstimatedFromItsLastReading(double readingHour, double level, double expectedLevel, int expectedEnergy)
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var measuredAt = host.Now.AddHours(readingHour);
        var load = await StartAsync(host, "Small");
        _small.Report((decimal)level, measuredAt);

        // Act
        await host.AdvanceAsync(TimeSpan.FromHours(10));

        // Assert
        Assert.Equal(new VehicleStatus("Small", (decimal)expectedLevel, UnknownReason: null, measuredAt, expectedEnergy), load.VehicleStatus);
        Assert.Equal((expectedEnergy > 0, (decimal)expectedLevel), (load.VehicleStatus!.IsEstimated, load.VehicleLevel));
    }

    [Fact]
    public async Task WhenTheCarReportsTheSameLevelAgain_ThenTheNewTimeCounts()
    {
        // Arrange: 40 % before the car left the last time, and again when it has come back.
        await using var host = new EnergyTestHost();
        var load = await StartAsync(host, "Small");
        _small.Report(0.4m, host.Now.AddHours(-20));
        await host.AdvanceAsync(TimeSpan.FromHours(10));
        var before = load.VehicleStatus;

        // Act
        _small.Report(0.4m, host.Now.AddHours(-1));
        await host.AdvanceAsync(TimeSpan.FromMinutes(1));

        // Assert
        Assert.Equal((null, VehicleLevelUnknownReason.UnpluggedSinceReading), (before!.Level, before.UnknownReason));
        Assert.Equal((0.4m, null), (load.VehicleStatus!.Level, load.VehicleStatus.UnknownReason));
    }

    [Fact]
    public async Task WhenTheCarHasNeverReported_ThenItsLevelIsUnknown()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var load = await StartAsync(host, "Small");

        // Act
        await host.AdvanceAsync(TimeSpan.FromHours(10));

        // Assert
        Assert.Equal(new VehicleStatus("Small", Level: null, VehicleLevelUnknownReason.NoReading, MeasuredAt: null, ChargedEnergy: 0m), load.VehicleStatus);
    }

    [Fact]
    public async Task WhenTheCarReportsThatItIsNotPluggedIn_ThenItsLevelIsNotTheOneOfTheGuest()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var load = await StartAsync(host, "Small");
        _small.Report(0.2m, host.Now.AddHours(9), isPluggedIn: false);

        // Act
        await host.AdvanceAsync(TimeSpan.FromHours(10));

        // Assert
        Assert.Equal((null, VehicleLevelUnknownReason.NotPluggedIn), (load.VehicleStatus!.Level, load.VehicleStatus.UnknownReason));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public async Task WhenTheCarOftenReportsFromElsewhere_ThenItsLevelIsNotTheOneOfTheGuest(int minutes)
    {
        // Arrange: it has left an hour before the guest came, and reports that again and again.
        await using var host = new EnergyTestHost();
        var load = await StartAsync(host, "Small");
        _small.Report(0.2m, host.Now.AddHours(6), isPluggedIn: false);
        await host.AdvanceAsync(TimeSpan.FromHours(7));

        // Act
        var reasons = new List<VehicleLevelUnknownReason?>();
        for (var minute = 0; minute < 20; minute += minutes)
        {
            _small.Report(0.2m, host.Now, isPluggedIn: false);
            await host.AdvanceAsync(TimeSpan.FromMinutes(minutes));
            reasons.Add(load.VehicleStatus?.UnknownReason);
        }

        // Assert: after the reporting delay of 2 min, also while a new report has just come.
        Assert.All(reasons.Skip(1 + 5 / minutes), reason => Assert.Equal(VehicleLevelUnknownReason.NotPluggedIn, reason));
    }

    [Fact]
    public async Task WhenTheCarReportsItsDepartureBeforeTheCharger_ThenItsLevelStaysKnownUntilThen()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var load = await StartAsync(host, "Small");
        _small.Report(0.2m, host.Now.AddHours(9));
        await host.AdvanceAsync(TimeSpan.FromHours(10));

        // Act
        _small.Report(0.2m, host.Now, isPluggedIn: false);
        await host.AdvanceAsync(TimeSpan.FromMinutes(1));

        // Assert
        Assert.Equal(0.2m, load.VehicleLevel);
    }

    [Fact]
    public async Task WhenTheChargerAlreadyReportsTheDeparture_ThenNobodySpeaksOfAnotherCar()
    {
        // Arrange: the session is still open for some minutes, because a short unplugging does not end it.
        await using var host = new EnergyTestHost();
        var load = await StartAsync(host, "Small");
        _small.Report(0.2m, host.Now.AddHours(9));
        await host.AdvanceAsync(TimeSpan.FromHours(10));

        // Act
        host.Charger.IsPluggedIn = false;
        _small.Report(0.2m, host.Now, isPluggedIn: false);
        await host.AdvanceAsync(TimeSpan.FromMinutes(4));

        // Assert
        Assert.Equal(("Small", null), (load.AssumedVehicle, load.VehicleStatus));
    }

    [Fact]
    public async Task WhenTheGridMeterWasOffline_ThenTheEnergyOfTheWallboxStillCounts()
    {
        // Arrange: 11.04 kW from 07:00 on, and no value of the grid for 40 min of it.
        await using var host = new EnergyTestHost();
        host.House.Record("/Grid/Power", host.Now.AddHours(7).AddMinutes(10), null).Record("/Grid/Power", host.Now.AddHours(7).AddMinutes(50), 11_540m);
        var load = await StartAsync(host, "Small");
        _small.Report(0.4m, host.Now.AddHours(2));

        // Act
        await host.AdvanceAsync(TimeSpan.FromHours(10));

        // Assert
        Assert.Equal((0.5656m, 11_040m), (load.VehicleLevel, load.VehicleStatus!.ChargedEnergy));
    }

    [Fact]
    public async Task WhenTheRecordedLevelDidNotRise_ThenItIsAnotherCarAlsoAfterARestart()
    {
        // Arrange: the recorded levels since the plug in stay nearly the same, while 16.56 points were charged.
        await using var host = new EnergyTestHost();
        for (var minute = 5; minute <= 60; minute += 5)
        {
            host.House.Record("/Small/BatteryLevel", host.Now.AddHours(7).AddMinutes(minute), minute % 10 == 0 ? 0.2m : 0.201m);
        }

        await host.AdvanceWithoutManagerAsync(TimeSpan.FromHours(10));
        _small.Report(0.2m, host.Now.AddHours(-2), isPluggedIn: null);

        // Act: it has seen nothing of it itself.
        var load = await StartAsync(host, "Small");

        // Assert
        Assert.Equal((null, VehicleLevelUnknownReason.OtherCar), (load.VehicleStatus!.Level, load.VehicleStatus.UnknownReason));
    }

    [Fact]
    public async Task WhenTheCarLeaves_ThenThereIsNoStatus()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var load = await StartAsync(host, "Small");
        _small.Report(0.4m, host.Now.AddHours(8));
        await host.AdvanceAsync(TimeSpan.FromHours(10));

        // Act
        await host.AdvanceAsync(TimeSpan.FromHours(10));

        // Assert
        Assert.Equal((null, null, null), (load.VehicleStatus, load.VehicleLevel, load.DetectedVehicle));
    }

    [Fact]
    public async Task WhenTheResultsAreGone_ThenNoCarIsDetectedAnymore()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        host.House.RecordPluggedIn("/Large/IsPluggedIn", host.Now.AddHours(7), true);
        var load = await StartAsync(host, "Small", "Large");
        await host.AdvanceAsync(TimeSpan.FromHours(10));
        var before = load.DetectedVehicle;

        // Act
        var manager = load.TryGetFirstParent<EnergyManager>()!;
        manager.SimulationStart = DateOnly.FromDateTime(host.Now.UtcDateTime).AddDays(2);
        await host.AdvanceAsync(TimeSpan.FromMinutes(1));

        // Assert
        Assert.Equal(("Large", null, null), (before, load.DetectedVehicle, load.VehicleStatus));
    }

    [Fact]
    public async Task WhenOneOfSeveralCarsReportsItsPlug_ThenItIsAssumedUntilTheOwnerPicksAnotherOne()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        host.House.RecordPluggedIn("/Large/IsPluggedIn", host.Now.AddHours(7), true);
        var load = await StartAsync(host, "Small", "Large");
        _small.Report(0.2m, host.Now.AddHours(9));
        _large.Report(0.5m, host.Now.AddHours(9));

        // Act
        await host.AdvanceAsync(TimeSpan.FromHours(10));
        var detected = (load.DetectedVehicle, load.AssumedVehicle, load.VehicleLevel);
        await load.SelectVehicleAsync("Small", CancellationToken.None);
        var picked = (load.DetectedVehicle, load.AssumedVehicle, load.VehicleLevel);
        await load.SelectGuestAsync(CancellationToken.None);

        // Assert: a choice shows at once.
        Assert.Equal(("Large", "Large", 0.5m), detected);
        Assert.Equal(("Large", "Small", 0.2m), picked);
        Assert.Equal((null, null), (load.AssumedVehicle, load.VehicleStatus));
    }

    [Fact]
    public async Task WhenTheSettingsAreSaved_ThenTheNewLoadKeepsTheStatus()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var load = await StartAsync(host, "Small", "Large");
        host.House.RecordPluggedIn("/Large/IsPluggedIn", host.Now.AddHours(7), true);
        _large.Report(0.5m, host.Now.AddHours(9));
        await host.AdvanceAsync(TimeSpan.FromHours(10));

        // Act
        var edited = CreateLoad("Small", "Large");
        edited.CopyStateFrom(load);

        // Assert
        Assert.NotNull(load.VehicleStatus);
        Assert.Equal((load.VehicleStatus, load.AssumedVehicle), (edited.VehicleStatus, edited.AssumedVehicle));
    }

    private async Task<ChargerLoad> StartAsync(EnergyTestHost host, params string[] vehicles)
    {
        host.Add("Small", _small);
        host.Add("Large", _large);
        var manager = host.CreateManager();
        var load = CreateLoad(vehicles);
        manager.Loads = new Dictionary<string, FlexibleLoadAdapter> { ["Car"] = load };
        host.Add("Storage", new TestStorage(host.CreateSerializer()) { Manager = manager });
        await host.RunUpdateAsync(() => host.StartWithoutWaitingAsync(manager));
        return load;
    }

    private static ChargerLoad CreateLoad(params string[] vehicles) => new()
    {
        ChargerPath = "/Charger",
        Vehicles = vehicles.ToDictionary(name => name, name => new VehicleConfiguration { VehiclePath = $"/{name}", Capacity = 60m })
    };
}
