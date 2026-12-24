using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Vehicles;
using HomeBlaze.Energy.Loads.Vehicles.Levels;
using HomeBlaze.Energy.Tests.Testing.Graph;

namespace HomeBlaze.Energy.Tests.Loads.Vehicles;

/// <summary>
/// The one estimate of the charge level that the page shows and the control uses. In the history, a car of 60 kWh is plugged in from 07:00 to 19:00 and gets
/// 11.04 kWh until 08:00.
/// </summary>
public class VehicleTrackerTests
{
    private readonly TestReportingVehicle _small = new();
    private readonly TestReportingVehicle _large = new();

    [Fact]
    public async Task WhenNothingIsRecordedYet_ThenTheLevelIsWhatTheControlHasSeen()
    {
        // Arrange: as right after a start. 6 kWh were charged since the reading.
        await using var host = new EnergyTestHost();
        var load = Add(host, CreateLoad("Small"));
        _small.Report(0.1m, host.Now.AddHours(-1));

        // Act
        load.VehicleTracker.Follow(CreateSession(host, pluggedInHoursAgo: 2, _ => 6000m));

        // Assert
        Assert.Equal((0.19m, 6000m, true), (load.VehicleStatus!.Level, load.VehicleStatus.ChargedEnergy, load.VehicleTracker.RequestsFastPower));

        // Act: 8 kWh more.
        load.VehicleTracker.Follow(CreateSession(host, pluggedInHoursAgo: 2, _ => 14_000m));

        // Assert
        Assert.Equal((0.31m, false), (load.VehicleLevel, load.VehicleTracker.RequestsFastPower));
    }

    [Fact]
    public async Task WhenASessionIsRecorded_ThenItCountsWithTheEnergySince()
    {
        // Arrange: 5.52 kWh are recorded after the reading. The control has seen the car only since a restart, and 1 kWh since the end of the recorded time.
        await using var host = new EnergyTestHost();
        _small.Report(0.4m, host.Now.AddHours(7.5));
        var load = await StartAsync(host, "Small");
        await host.AdvanceAsync(TimeSpan.FromHours(10));
        Assert.Equal(0.4828m, load.VehicleLevel);

        // Act
        load.VehicleTracker.Follow(CreateSession(host, pluggedInHoursAgo: 0.1, since => since > host.Now.AddMinutes(-15) ? 1000m : 99_000m));

        // Assert
        Assert.Equal((0.4978m, 6520m), (load.VehicleLevel, load.VehicleStatus!.ChargedEnergy));
    }

    [Fact]
    public async Task WhenNoGridMeterWasRecorded_ThenTheLevelIsStillKnown()
    {
        // Arrange: there are no results, because no time is covered.
        await using var host = new EnergyTestHost();
        host.Add("Unrecorded", new TestMeter());
        _small.Report(0.4m, host.Now.AddHours(7.5));
        var load = Add(host, CreateLoad("Small"));
        var manager = (EnergyManager)host.Root.Children[EnergyTestHost.ManagerName];
        manager.Site.GridMeters[0].Path = "/Unrecorded/Power";
        await host.StartAsync(manager);

        // Act
        await host.AdvanceAsync(TimeSpan.FromHours(10));

        // Assert
        Assert.Equal((null, 0.4828m), (manager.Saving, load.VehicleLevel));
    }

    [Theory]
    [InlineData(60, 0.3, 0.4828, false)]
    [InlineData(60, 0.7, 0.4828, true)]
    [InlineData(30, 0.3, 0.5656, false)]
    public async Task WhenTheSettingsOfACarAreSaved_ThenTheyCountAlsoBeforeTheyAreSimulated(int capacity, double minimumLevel, double level, bool requestsFastPower)
    {
        // Arrange
        await using var host = new EnergyTestHost();
        _small.Report(0.4m, host.Now.AddHours(7.5));
        await StartAsync(host, "Small");
        await host.AdvanceAsync(TimeSpan.FromHours(10));

        // Act: the simulation does not run, as while it fails or calculates for long.
        var saved = CreateLoad("Small");
        (saved.Vehicles["Small"].Capacity, saved.Vehicles["Small"].MinimumLevel) = (capacity, (decimal)minimumLevel);
        Save(host, saved);
        saved.VehicleTracker.Follow(CreateSession(host, pluggedInHoursAgo: 3, _ => 0m));

        // Assert
        Assert.Equal(((decimal)level, requestsFastPower), (saved.VehicleLevel, saved.VehicleTracker.RequestsFastPower));
    }

    [Fact]
    public async Task WhenACarIsAdded_ThenTheControlKnowsItBeforeItIsSimulated()
    {
        // Arrange: the recorded session does not know any car.
        await using var host = new EnergyTestHost();
        await StartAsync(host);
        await host.AdvanceAsync(TimeSpan.FromHours(10));
        _small.Report(0.2m, host.Now);

        // Act
        var saved = CreateLoad("Small");
        Save(host, saved);
        saved.VehicleTracker.Follow(CreateSession(host, pluggedInHoursAgo: 3, _ => 0m));

        // Assert
        Assert.Equal(("Small", 0.2m, true), (saved.AssumedVehicle, saved.VehicleLevel, saved.VehicleTracker.RequestsFastPower));
    }

    [Fact]
    public async Task WhenTheAddressOfACarIsChanged_ThenWhatTheFormerOneHasReportedDoesNotCount()
    {
        // Arrange: the former one has reported later than the new one.
        await using var host = new EnergyTestHost();
        host.House.Record("/Small/BatteryLevel", host.Now.AddHours(9), 0.2m);
        _small.Report(0.2m, host.Now.AddHours(9));
        _large.Report(0.6m, host.Now.AddHours(8.5));
        await StartAsync(host, "Small");
        await host.AdvanceAsync(TimeSpan.FromHours(10));

        // Act
        var saved = CreateLoad("Small");
        saved.Vehicles["Small"].VehiclePath = "/Large";
        Save(host, saved);
        saved.VehicleTracker.Follow(CreateSession(host, pluggedInHoursAgo: 3, _ => 0m));

        // Assert
        Assert.Equal(0.6m, saved.VehicleLevel);
    }

    [Fact]
    public async Task WhenTheSettingsAreSavedAndTheControlEnds_ThenWhatItHasSeenDoesNotStay()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        _small.Report(0.4m, host.Now.AddHours(7.5));
        var load = await StartAsync(host, "Small");
        await host.AdvanceAsync(TimeSpan.FromHours(10));
        load.VehicleTracker.Follow(CreateSession(host, pluggedInHoursAgo: 3, _ => 1000m));
        Assert.Equal(0.4978m, load.VehicleLevel);

        // Act: the control still has the load from before.
        var saved = CreateLoad("Small");
        Save(host, saved);
        load.VehicleTracker.EndFollowing();

        // Assert
        Assert.Equal(0.4828m, saved.VehicleLevel);
    }

    [Fact]
    public async Task WhenTheCarWasOnlyUnpluggedForAMoment_ThenItsLevelStaysKnown()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        _small.Report(0.4m, host.Now.AddHours(8.5));
        var load = await StartAsync(host, "Small");
        await host.AdvanceAsync(TimeSpan.FromHours(10));

        // Act: for 2 min, which is the same charging for the history.
        load.VehicleTracker.Follow(CreateSession(host, pluggedInHoursAgo: 0, _ => 0m) with { UnpluggedAt = host.Now.AddMinutes(-2) });

        // Assert
        Assert.Equal(0.4m, load.VehicleLevel);
    }

    [Fact]
    public async Task WhenAnotherCarIsUnpluggedForAMoment_ThenTheSessionOfTheFirstOneDoesNotCountAgain()
    {
        // Arrange: the other one has come after 5 min.
        await using var host = new EnergyTestHost();
        _small.Report(0.4m, host.Now.AddHours(8.5));
        var load = await StartAsync(host, "Small");
        await host.AdvanceAsync(TimeSpan.FromHours(10));
        var followed = load.VehicleTracker.Follow(CreateSession(host, pluggedInHoursAgo: 1d / 60, _ => 0m) with { UnpluggedAt = host.Now.AddMinutes(-6) });
        Assert.Null(load.VehicleLevel);

        // Act
        load.VehicleTracker.Follow(followed with { PluggedInAt = host.Now, UnpluggedAt = host.Now.AddSeconds(-30) });

        // Assert
        Assert.Null(load.VehicleLevel);
    }

    [Fact]
    public async Task WhenAnotherCarWasPluggedInSinceTheRecordedTime_ThenTheRecordedSessionDoesNotCountAnymore()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        _small.Report(0.4m, host.Now.AddHours(8.5));
        var load = await StartAsync(host, "Small");
        await host.AdvanceAsync(TimeSpan.FromHours(10));
        var session = CreateSession(host, pluggedInHoursAgo: 1d / 60, _ => 0m) with { UnpluggedAt = host.Now.AddMinutes(-5) };

        // Act
        load.VehicleTracker.Follow(session);

        // Assert: the car can have been driven since.
        Assert.Equal((null, VehicleLevelUnknownReason.UnpluggedSinceReading), (load.VehicleLevel, load.VehicleStatus!.UnknownReason));

        // Act: for the history, it was never unplugged. The results are 3.5 min behind.
        await host.AdvanceAsync(TimeSpan.FromMinutes(4));

        // Assert
        Assert.Equal(0.4m, load.VehicleLevel);
    }

    [Fact]
    public async Task WhenSeveralCarsChargeHere_ThenItIsTheOneFromBeforeTheRestartUntilTheHistorySaysMore()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        host.House.RecordPluggedIn("/Large/IsPluggedIn", host.Now.AddHours(7), true);
        await host.AdvanceWithoutManagerAsync(TimeSpan.FromHours(10));
        _small.Report(0.2m, host.Now);
        _large.Report(0.5m, host.Now);
        var load = Add(host, CreateLoad("Small", "Large"));
        var session = CreateSession(host, pluggedInHoursAgo: 3, _ => 0m);

        // Act
        var followed = load.VehicleTracker.Follow(session with { VehicleName = "Small" });

        // Assert
        Assert.Equal(("Small", "Small", 0.2m), (followed.VehicleName, load.DetectedVehicle, load.VehicleLevel));

        // Act
        await host.StartAsync((EnergyManager)host.Root.Children[EnergyTestHost.ManagerName]);
        followed = load.VehicleTracker.Follow(followed);

        // Assert
        Assert.Equal(("Large", "Large", 0.5m), (followed.VehicleName, load.DetectedVehicle, load.VehicleLevel));
    }

    [Fact]
    public async Task WhenTheCarReportsTheMinimumLevelInWholePercent_ThenItDoesNotRequestFullPowerAgain()
    {
        // Arrange: at 29 %, it charges at once until half a point above 30 %.
        await using var host = new EnergyTestHost();
        host.House.Record("/Small/BatteryLevel", host.Now.AddHours(8.5), 0.29m);
        _small.Report(0.29m, host.Now.AddHours(8.5));
        var load = await StartAsync(host, "Small");
        await host.AdvanceAsync(TimeSpan.FromHours(10));
        var followed = load.VehicleTracker.Follow(CreateSession(host, pluggedInHoursAgo: 3, _ => 0m));
        Assert.True(load.VehicleTracker.RequestsFastPower);
        followed = load.VehicleTracker.Follow(followed with { GetChargedEnergySince = _ => 900m });
        Assert.Equal((0.3035m, true), (load.VehicleLevel, load.VehicleTracker.RequestsFastPower));
        followed = load.VehicleTracker.Follow(followed with { GetChargedEnergySince = _ => 1100m });
        Assert.Equal((0.3065m, false), (load.VehicleLevel, load.VehicleTracker.RequestsFastPower));

        // Act
        _small.Report(0.3m, host.Now);
        load.VehicleTracker.Follow(followed with { GetChargedEnergySince = _ => 0m });

        // Assert
        Assert.Equal((0.3m, false), (load.VehicleLevel, load.VehicleTracker.RequestsFastPower));
    }

    [Theory]
    [InlineData(WhenUnknown.Fast, true)]
    [InlineData(WhenUnknown.SurplusOnly, false)]
    public async Task WhenItIsNotClearWhichCarItIs_ThenTheSettingDecides(WhenUnknown whenUnknown, bool requestsFastPower)
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var load = Add(host, CreateLoad("Small", "Large"));
        load.WhenUnknown = whenUnknown;

        // Act
        load.VehicleTracker.Follow(CreateSession(host, pluggedInHoursAgo: 1, _ => 0m));

        // Assert
        Assert.Equal((null, null, requestsFastPower), (load.DetectedVehicle, load.VehicleStatus, load.VehicleTracker.RequestsFastPower));

        // Act
        load.VehicleTracker.Follow(CreateSession(host, pluggedInHoursAgo: 1, _ => 0m) with { PluggedInAt = null });

        // Assert
        Assert.False(load.VehicleTracker.RequestsFastPower);
    }

    [Fact]
    public async Task WhenTheControlEnds_ThenWhatItHasSeenDoesNotCountAnymore()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var load = Add(host, CreateLoad("Small"));
        _small.Report(0.1m, host.Now);
        load.VehicleTracker.Follow(CreateSession(host, pluggedInHoursAgo: 1, _ => 0m));
        Assert.NotNull(load.VehicleStatus);

        // Act
        load.VehicleTracker.EndFollowing();

        // Assert
        Assert.Equal((null, null, false), (load.VehicleStatus, load.DetectedVehicle, load.VehicleTracker.RequestsFastPower));
    }

    private static FollowedSession CreateSession(EnergyTestHost host, double pluggedInHoursAgo, Func<DateTimeOffset, decimal> getChargedEnergySince) => new()
    {
        State = new VehicleLevelState(),
        PluggedInAt = host.Now.AddHours(-pluggedInHoursAgo),
        UnpluggedAt = null,
        GetChargedEnergySince = getChargedEnergySince
    };

    private static ChargerLoad CreateLoad(params string[] vehicles) => new()
    {
        ChargerPath = "/Charger",
        Vehicles = vehicles.ToDictionary(name => name, name => new VehicleConfiguration { VehiclePath = $"/{name}", Capacity = 60m })
    };

    private static void Save(EnergyTestHost host, ChargerLoad load) =>
        ((EnergyManager)host.Root.Children[EnergyTestHost.ManagerName]).Loads = new Dictionary<string, FlexibleLoadAdapter> { ["Car"] = load };

    private ChargerLoad Add(EnergyTestHost host, ChargerLoad load)
    {
        host.Add("Small", _small);
        host.Add("Large", _large);
        var manager = host.CreateManager();
        manager.Loads = new Dictionary<string, FlexibleLoadAdapter> { ["Car"] = load };
        host.Add(EnergyTestHost.ManagerName, manager);
        return load;
    }

    private async Task<ChargerLoad> StartAsync(EnergyTestHost host, params string[] vehicles)
    {
        var load = Add(host, CreateLoad(vehicles));
        await host.StartAsync((EnergyManager)host.Root.Children[EnergyTestHost.ManagerName]);
        return load;
    }
}
