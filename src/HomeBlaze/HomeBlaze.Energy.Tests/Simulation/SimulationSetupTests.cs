using System.Globalization;
using HomeBlaze.Energy.Allocation.Circuits;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Vehicles;
using HomeBlaze.Energy.Simulation.House;
using HomeBlaze.Energy.Simulation.Recording.Sources;
using HomeBlaze.Energy.Simulation.Setup;
using HomeBlaze.Energy.Site;
using HomeBlaze.Energy.Tests.Testing;
using HomeBlaze.Energy.Tests.Testing.Graph;

namespace HomeBlaze.Energy.Tests.Simulation;

public class SimulationSetupTests
{
    [Fact]
    public void WhenThereAreSeveralBatteries_ThenTheyBecomeOneWeightedByTheirCapacity()
    {
        // Arrange
        var host = new EnergyTestHost();
        var manager = host.CreateManager();
        manager.Site.Batteries =
        [
            CreateBattery("/First", capacity: 10m, reserveLevel: 0.1m, efficiency: 0.9m, power: 5000m),
            CreateBattery("/Second", capacity: 30m, reserveLevel: 0.2m, efficiency: 0.8m, power: 3000m)
        ];

        // Act
        var setup = Build(host, manager, out _);

        // Assert
        Assert.Equal(new BatteryOptions(40000m, 0.175m, 8000m, 8000m, 0.825m), setup.Options.Battery);
        Assert.Equal(8000m, setup.Options.Site.MaximumBatteryChargePower);
        Assert.Equal(
            [new RecordedBattery("Battery 1", "/First/BatteryPower", true, "/First/BatteryLevel", 10000m), new RecordedBattery("Battery 2", "/Second/BatteryPower", true, "/Second/BatteryLevel", 30000m)],
            setup.Sources.Batteries.ToArray());
    }

    [Fact]
    public void WhenALoadHasItsOwnTiming_ThenItReplacesOnlyWhatItSets()
    {
        // Arrange
        var host = new EnergyTestHost();
        var manager = host.CreateManager();
        manager.Timing = new TimingConfiguration { StartDelay = TimeSpan.FromMinutes(1), StopDelay = TimeSpan.FromMinutes(2) };
        manager.Loads["Car"].Timing = new TimingConfiguration { StopDelay = TimeSpan.FromMinutes(3) };
        manager.Loads["Car"].WhenNoSurplus = WhenNoSurplus.Minimum;

        // Act
        var options = Build(host, manager, out _).Options.Loads.Single().Options;

        // Assert
        Assert.Equal(
            new LoadOptions
            {
                StartDelay = TimeSpan.FromMinutes(1),
                StopDelay = TimeSpan.FromMinutes(3),
                WhenNoSurplus = WhenNoSurplus.Minimum,
                ChangeThreshold = 690m
            },
            options);
    }

    [Fact]
    public void WhenAPathLeadsToAnotherPlace_ThenItsCanonicalPathIsRead()
    {
        // Arrange: relative paths start at the manager.
        var host = new EnergyTestHost();
        var manager = host.CreateManager();
        host.Add(EnergyTestHost.ManagerName, manager);
        manager.Site.GridMeters[0].Path = "../Grid/Power";

        // Act
        var setup = Build(host, manager, out var paths);

        // Assert
        Assert.Equal("/Grid/Power", setup.Sources.Grid.Single().Path);
        Assert.Empty(paths.Missing);
    }

    [Fact]
    public void WhenTheVoltageIsAnother_ThenAOnePhaseChargerFitsItsCableExactly()
    {
        // Arrange
        var host = new EnergyTestHost();
        var manager = CreateFullManager(host);
        var charger = (ChargerLoad)manager.Loads["Car"];
        (manager.Site.Voltage, charger.Phases, charger.MaximumCurrent) = (240m, 1, 16m);

        // Act
        var options = Build(host, manager, out _).Options;

        // Assert
        var load = options.Loads.Single();
        var circuit = new Circuit(options.Circuits.Single());
        Assert.Equal((1440m, 3840m, 240m), (load.PowerModel.MinimumPower, load.PowerModel.MaximumPower, load.Options.ChangeThreshold));
        Assert.True(circuit.CanTake(3840m, phases: 1));
        Assert.False(circuit.CanTake(3841m, phases: 1));
    }

    [Fact]
    public async Task WhenOnlyTheVoltageDiffers_ThenTheResultsAreOthersAndWithoutASettingThoseOf230Volts()
    {
        // Arrange: the cable lets the car charge with less than its charger could.
        await using var host = new EnergyTestHost();
        var unset = CreateManagerOnCable();
        var (nominal, higher) = (CreateManagerOnCable(), CreateManagerOnCable());
        (nominal.Site.Voltage, higher.Site.Voltage) = (230m, 240m);

        // Act
        var results = new List<string>();
        foreach (var manager in new[] { unset, nominal, higher })
        {
            results.Add(ResultDescription.Describe(await host.SimulateAsync(manager, host.Now)));
        }

        // Assert
        Assert.Equal(results[0], results[1]);
        Assert.NotEqual(results[0], results[2]);

        EnergyManager CreateManagerOnCable()
        {
            var manager = host.CreateManager();
            manager.Circuits = new Dictionary<string, CircuitConfiguration> { ["Cars"] = new() { MaximumCurrent = 12m } };
            manager.Loads["Car"].Circuit = "Cars";
            return manager;
        }
    }

    [Theory]
    [InlineData("2026-03-29", "2026-03-28T23:00:00Z")]
    [InlineData("2026-10-26", "2026-10-25T23:00:00Z")]
    public void WhenADayStarts_ThenItIsTheLocalMidnight(string date, string expected)
    {
        // Act
        var start = SimulationSetup.GetStart(
            DateOnly.Parse(date, CultureInfo.InvariantCulture), default, TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich"));

        // Assert
        Assert.Equal(DateTimeOffset.Parse(expected, CultureInfo.InvariantCulture), start);
    }

    [Fact]
    public void WhenTheClockChangesAtMidnight_ThenTheDayStartsAfterIt()
    {
        // Arrange: in this time zone, 00:00 to 01:00 does not exist on this day.
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById("America/Santiago");

        // Act
        var start = SimulationSetup.GetStart(new DateOnly(2026, 9, 6), default, timeZone);

        // Assert
        Assert.Equal(new DateTimeOffset(2026, 9, 6, 4, 0, 0, TimeSpan.Zero), start);
    }

    [Fact]
    public void WhenNothingChanges_ThenTheSetupIsTheSame()
    {
        // Arrange
        var host = new EnergyTestHost();

        // Act & Assert
        Assert.True(Build(host, CreateFullManager(host), out _).IsSameAs(Build(host, CreateFullManager(host), out _)));
    }

    [Theory]
    [InlineData("USD")]
    [InlineData("usd")]
    [InlineData(" ")]
    public void WhenOnlyTheCurrencyChanges_ThenTheSetupIsTheSame(string currency)
    {
        // Arrange
        var host = new EnergyTestHost();
        var changed = CreateFullManager(host);
        changed.Tariff.Currency = currency;

        // Act & Assert
        Assert.True(Build(host, CreateFullManager(host), out _).IsSameAs(Build(host, changed, out _)));
    }

    public static TheoryData<string> ChangeNames => [.. Changes.Keys];

    private static readonly Dictionary<string, Action<EnergyManager>> Changes = new()
    {
        ["start"] = manager => manager.SimulationStart = new DateOnly(2026, 6, 2),
        ["grid"] = manager => manager.Site.GridMeters[0].IsInverted = true,
        ["production"] = manager => manager.Site.ProductionMeters = [],
        ["production includes battery"] = manager => manager.Site.ProductionIncludesBattery = false,
        ["battery sign"] = manager => manager.Site.Batteries[0].IsInverted = false,
        ["battery"] = manager => manager.Site.Batteries[0].MaximumDischargePower = 100m,
        ["voltage"] = manager => manager.Site.Voltage = 240m,
        ["site"] = manager => manager.Site.ResidualPower = 0m,
        ["delay"] = manager => ((ChargerLoad)manager.Loads["Car"]).ReportingDelay = TimeSpan.FromMinutes(4),
        ["current"] = manager => ((ChargerLoad)manager.Loads["Car"]).MaximumCurrent = 10m,
        ["cars"] = manager => GetLoad(manager).Vehicles = [],
        ["capacity of a car"] = manager => GetLoad(manager).Vehicles["Small"].Capacity = 50m,
        ["minimum level of a car"] = manager => GetLoad(manager).Vehicles["Small"].MinimumLevel = 0.4m,
        ["unknown level"] = manager => GetLoad(manager).WhenUnknown = WhenUnknown.Fast,
        ["priority"] = manager => manager.Loads["Car"].Priority = 2,
        ["timing"] = manager => manager.Timing.ChangeInterval = TimeSpan.Zero,
        ["circuit"] = manager => manager.Circuits["Cars"].MaximumCurrent = 10m,
        ["price"] = manager => manager.Tariff.ExportPrice = 0m,
        ["holidays"] = manager => manager.Tariff.Holidays = [],
        ["period"] = manager => manager.Tariff.Periods = [CreatePeriod(fromMonth: 2, importPrice: 0.2m)],
        ["window"] = manager => manager.Tariff.Periods = [CreatePeriod(fromMonth: 1, importPrice: 0.25m)],
        ["price of a period"] = manager => manager.Tariff.Periods = [CreatePeriod(fromMonth: 1, importPrice: 0.2m, exportPrice: 0.12m)],
        ["window of the tariff"] = manager => manager.Tariff.Windows = [new TariffWindowConfiguration { To = new TimeOnly(5, 0), ImportPrice = 0.2m }],
        ["no window of the tariff"] = manager => manager.Tariff.Windows = [],
        ["no periods"] = manager => manager.Tariff.Periods = []
    };

    [Fact]
    public void WhenTheOwnerPicksACar_ThenTheSetupIsTheSame()
    {
        // Arrange: the simulation finds out the car from the recorded values.
        var host = new EnergyTestHost();
        var changed = CreateFullManager(host);
        GetLoad(changed).VehicleSelection = new VehicleSelection { Name = "Small" };

        // Act & Assert
        Assert.True(Build(host, CreateFullManager(host), out _).IsSameAs(Build(host, changed, out _)));
    }

    [Fact]
    public void WhenACarIsConfigured_ThenItsRecordedValuesAndThePhasesAreRead()
    {
        // Arrange
        var host = new EnergyTestHost();
        var manager = CreateFullManager(host);

        // Act
        var sources = Build(host, manager, out _).Sources;
        GetLoad(manager).Vehicles = [];
        var sourcesWithoutCar = Build(host, manager, out _).Sources;

        // Assert
        Assert.Equal(
            [new RecordedVehicle("Car", "Small", "/Vehicle/BatteryLevel", "/Vehicle/ChargeLimit", "/Vehicle/IsPluggedIn", "/Vehicle/IsCharging")],
            sources.Vehicles.ToArray());
        Assert.Equal("/Charger/ChargingPhases", sources.Chargers.Single().PhasesPath);
        Assert.Empty(sourcesWithoutCar.Vehicles);
        Assert.Null(sourcesWithoutCar.Chargers.Single().PhasesPath);
    }

    [Theory]
    [MemberData(nameof(ChangeNames))]
    public void WhenASettingChanges_ThenTheSetupIsAnother(string name)
    {
        // Arrange
        var host = new EnergyTestHost();
        var changed = CreateFullManager(host);
        Changes[name](changed);

        // Act & Assert
        Assert.False(Build(host, CreateFullManager(host), out _).IsSameAs(Build(host, changed, out _)));
    }

    private static EnergyManager CreateFullManager(EnergyTestHost host)
    {
        host.Add("Vehicle", new TestVehicle());
        var manager = host.CreateManager();
        GetLoad(manager).Vehicles = new Dictionary<string, VehicleConfiguration> { ["Small"] = new() { VehiclePath = "/Vehicle", Capacity = 60m } };
        manager.Site.Batteries = [CreateBattery("/First", capacity: 10m, reserveLevel: 0.1m, efficiency: 0.9m, power: 5000m)];
        manager.Circuits = new Dictionary<string, CircuitConfiguration> { ["Cars"] = new() { MaximumCurrent = 16m } };
        manager.Loads["Car"].Circuit = "Cars";
        manager.Tariff.Periods = [CreatePeriod(fromMonth: 1, importPrice: 0.2m)];
        manager.Tariff.Windows = [new TariffWindowConfiguration { To = new TimeOnly(6, 0), ImportPrice = 0.2m }];
        manager.Tariff.Holidays = [new DateOnly(2026, 12, 25)];
        return manager;
    }

    private static ChargerLoad GetLoad(EnergyManager manager) => (ChargerLoad)manager.Loads["Car"];

    private static TariffPeriodConfiguration CreatePeriod(int fromMonth, decimal importPrice, decimal? exportPrice = null) =>
        new() { FromMonth = fromMonth, ExportPrice = exportPrice, Windows = [new TariffWindowConfiguration { ImportPrice = importPrice }] };

    private static BatteryReference CreateBattery(string path, decimal capacity, decimal reserveLevel, decimal efficiency, decimal power) => new()
    {
        LevelPath = $"{path}/BatteryLevel",
        PowerPath = $"{path}/BatteryPower",
        IsInverted = true,
        Capacity = capacity,
        ReserveLevel = reserveLevel,
        MaximumChargePower = power,
        MaximumDischargePower = power,
        RoundTripEfficiency = efficiency
    };

    private static SimulationSetup Build(EnergyTestHost host, EnergyManager manager, out RecordedPaths paths)
    {
        paths = new RecordedPaths(host.Resolver, manager);
        return new SimulationSetupBuilder(manager, paths, TimeZoneInfo.Utc).Build(host.Now);
    }
}
