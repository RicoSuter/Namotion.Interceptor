using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Configuration.Notifications;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Loads.Vehicles;
using HomeBlaze.Energy.Site;
using HomeBlaze.Energy.Tests.Testing.Graph;
using Microsoft.Extensions.Logging;

namespace HomeBlaze.Energy.Tests.Configuration;

public class InvalidConfigurationTests
{
    private static readonly Dictionary<string, (Action<EnergyManager> Change, string Message)> Cases = new()
    {
        ["no grid meter"] = (manager => manager.Site.GridMeters = [], "Site: GridMeters is empty. At least one grid meter is required."),
        ["path to a subject"] = (
            manager => manager.Site.GridMeters[0].Path = "/Grid",
            "Grid meter 1: Path '/Grid' leads to a subject. Add the name of its property, such as '/Grid/Power'."),
        ["level path to a subject"] = (
            manager => manager.Site.Batteries = [CreateBattery(battery => battery.LevelPath = "/Inverter")],
            "Battery 1: LevelPath '/Inverter' leads to a subject. Add the name of its property, such as '/Inverter/Level'."),
        ["topic"] = (
            manager => manager.NotifyAbout = (NotificationTopics)9, "Energy manager: NotifyAbout is 9. It must be None, or one or several of Problems, Throttling and Sessions."),
        ["no load"] = (manager => manager.Loads = [], "Loads is empty. At least one load is required."),
        ["unknown mode"] = (
            manager => manager.Loads["Car"].Mode = (FlexibleLoadMode)99, "Load 'Car': Mode is 99. It must be Off, Normal, Optimize or Fast."),
        ["unknown behavior without surplus"] = (
            manager => manager.Loads["Car"].WhenNoSurplus = (WhenNoSurplus)99, "Load 'Car': WhenNoSurplus is 99. It must be Off or Minimum."),
        ["no path"] = (manager => manager.Site.GridMeters[0].Path = " ", "Grid meter 1: Path is missing."),
        ["empty entry"] = (manager => manager.Site.ProductionMeters = [null!], "Production meter 1 is empty."),
        ["no number"] = (manager => manager.Site.GridMeters[0].Path = "/Grid/Name", "Grid meter 1: Path '/Grid/Name' leads to no number."),
        ["wrong unit"] = (
            manager => manager.Site.GridMeters[0].Path = "/Grid/PowerInKilowatts",
            "Grid meter 1: Path '/Grid/PowerInKilowatts' has the unit Kilowatt instead of Watt."),
        ["no history"] = (
            manager => manager.Site.GridMeters[0].Path = "/Grid/UnrecordedPower",
            "Grid meter 1: Path '/Grid/UnrecordedPower' leads to UnrecordedPower, which history does not record."),
        ["meter used twice"] = (
            manager => manager.Site.ProductionMeters[0].Path = "/Grid/Power",
            "Production meter 1: the path '/Grid/Power' is already used by Grid meter 1."),
        ["level outside"] = (
            manager => manager.Site.PriorityLevel = 40m, "Site: PriorityLevel is 40. The level must be from 0 to 1."),
        ["voltage too low"] = (manager => manager.Site.Voltage = 99m, "Site: Voltage is 99. It must be from 100 to 250."),
        ["voltage too high"] = (manager => manager.Site.Voltage = 400m, "Site: Voltage is 400. It must be from 100 to 250."),
        ["buffer below reserve"] = (
            manager =>
            {
                manager.Site.Batteries = [CreateBattery(battery => battery.ReserveLevel = 0.2m)];
                manager.Site.BufferLevel = 0.15m;
            },
            "Site: The BufferLevel 0.15 must be above the reserve level 0.2 of the battery, or 1 to switch it off."),
        ["reserve outside"] = (
            manager => manager.Site.Batteries = [CreateBattery(battery => battery.ReserveLevel = 10m)],
            "Battery 1: ReserveLevel is 10. The level must be from 0 to 1."),
        ["no capacity"] = (
            manager => manager.Site.Batteries = [CreateBattery(_ => { }), CreateBattery(battery => battery.Capacity = null)],
            "Battery 2: Capacity is missing."),
        ["level in the power"] = (
            manager => manager.Site.Batteries = [CreateBattery(battery => battery.PowerPath = "/Inverter/BatteryLevel")],
            "Battery 1: PowerPath '/Inverter/BatteryLevel' has the unit Percent instead of Watt."),
        ["empty load"] = (
            manager => manager.Loads = new Dictionary<string, FlexibleLoadAdapter> { ["Car"] = null! }, "Load 'Car' is empty."),
        ["no charger path"] = (manager => ((ChargerLoad)manager.Loads["Car"]).ChargerPath = null, "Load 'Car': ChargerPath is missing."),
        ["no charger"] = (
            manager => ((ChargerLoad)manager.Loads["Car"]).ChargerPath = "/Grid", "Load 'Car': ChargerPath '/Grid' leads to no vehicle charger."),
        ["charger used twice"] = (
            manager => manager.Loads = new Dictionary<string, FlexibleLoadAdapter>(manager.Loads) { ["Second"] = new ChargerLoad { ChargerPath = "/Charger" } },
            "Load 'Second': the path '/Charger/ChargingPower' is already used by Load 'Car'."),
        ["phases"] = (manager => ((ChargerLoad)manager.Loads["Car"]).Phases = 2, "Load 'Car': Phases is 2. It must be 1 or 3."),
        ["current"] = (
            manager => ((ChargerLoad)manager.Loads["Car"]).MaximumCurrent = 5.5m, "Load 'Car': MaximumCurrent is 5.5. It must be at least 6 A."),
        ["reporting delay"] = (
            manager => ((ChargerLoad)manager.Loads["Car"]).ReportingDelay = TimeSpan.FromHours(2),
            "Load 'Car': ReportingDelay is 02:00:00. It must be from zero to one hour."),
        ["allowance"] = (manager => manager.Loads["Car"].Allowance = -1m, "Load 'Car': Allowance must not be below 0."),
        ["no car path"] = (
            manager => AddVehicle(manager, vehicle => vehicle.VehiclePath = null), "Load 'Car', car 'Small': VehiclePath is missing."),
        ["no car"] = (
            manager => AddVehicle(manager, vehicle => vehicle.VehiclePath = "/Grid"),
            "Load 'Car', car 'Small': VehiclePath '/Grid' leads to no car that reports its charge level."),
        ["empty car"] = (
            manager => ((ChargerLoad)manager.Loads["Car"]).Vehicles = new Dictionary<string, VehicleConfiguration> { ["Small"] = null! },
            "Load 'Car', car 'Small' is empty."),
        ["name of a car"] = (
            manager => ((ChargerLoad)manager.Loads["Car"]).Vehicles = new Dictionary<string, VehicleConfiguration> { ["A/B"] = new() { VehiclePath = "/Vehicle", Capacity = 60m } },
            "Load 'Car', car 'A/B': The name is a part of addresses. It must not be empty or contain / [ ] or %."),
        ["no capacity of a car"] = (
            manager => AddVehicle(manager, vehicle => vehicle.Capacity = null), "Load 'Car', car 'Small': Capacity is missing."),
        ["capacity of a car"] = (
            manager => AddVehicle(manager, vehicle => vehicle.Capacity = 0m),
            "Load 'Car', car 'Small': Capacity is 0. The capacity must be above 0."),
        ["efficiency of a car"] = (
            manager => AddVehicle(manager, vehicle => vehicle.Efficiency = 90m),
            "Load 'Car', car 'Small': Efficiency is 90. The efficiency must be above 0 and at most 1."),
        ["minimum level of a car"] = (
            manager => AddVehicle(manager, vehicle => vehicle.MinimumLevel = 30m),
            "Load 'Car', car 'Small': MinimumLevel is 30. The level must be from 0 to 1."),
        ["same car twice"] = (
            manager =>
            {
                AddVehicle(manager, _ => { });
                ((ChargerLoad)manager.Loads["Car"]).Vehicles["Other"] = new VehicleConfiguration { VehiclePath = "/Vehicle", Capacity = 10m };
            },
            "Load 'Car': the cars 'Small' and 'Other' have the same VehiclePath."),
        ["unknown behavior without a level"] = (
            manager => ((ChargerLoad)manager.Loads["Car"]).WhenUnknown = (WhenUnknown)99,
            "Load 'Car': WhenUnknown is 99. It must be SurplusOnly or Fast."),
        ["unknown circuit"] = (
            manager => manager.Loads["Car"].Circuit = "Garage", "Circuits: The load 'Car' has the unknown circuit 'Garage'."),
        ["unknown parent"] = (
            manager => manager.Circuits = new Dictionary<string, CircuitConfiguration> { ["Cars"] = new() { Parent = "House" } },
            "Circuits: The circuit 'Cars' has the unknown parent 'House'."),
        ["negative circuit"] = (
            manager => manager.Circuits = new Dictionary<string, CircuitConfiguration> { ["Cars"] = new() { MaximumCurrent = -1m } },
            "Circuit 'Cars': MaximumCurrent is -1. The limit must not be below 0."),
        ["name of a load"] = (
            manager => manager.Loads = new Dictionary<string, FlexibleLoadAdapter> { ["Garage/left"] = new ChargerLoad { ChargerPath = "/Charger" } },
            "Load 'Garage/left': The name is a part of addresses. It must not be empty or contain / [ ] or %."),
        ["name of a circuit"] = (
            manager => manager.Circuits = new Dictionary<string, CircuitConfiguration> { ["Garage [1]"] = new() },
            "Circuit 'Garage [1]': The name is a part of addresses. It must not be empty or contain / [ ] or %."),
        ["circuit without a name"] = (
            manager => manager.Circuits = new Dictionary<string, CircuitConfiguration> { [" "] = new() },
            "Circuit ' ': The name is a part of addresses. It must not be empty or contain / [ ] or %."),
        ["too large capacity"] = (
            manager => manager.Site.Batteries = [CreateBattery(battery => battery.Capacity = decimal.MaxValue)], "Battery 1: A number is too large."),
        ["too large capacities together"] = (
            manager => manager.Site.Batteries =
            [
                CreateBattery(battery => battery.Capacity = 70_000_000_000_000_000_000_000_000m),
                CreateBattery(battery => (battery.PowerPath, battery.LevelPath, battery.Capacity) = ("/Gone/Power", "/Gone/Level", 70_000_000_000_000_000_000_000_000m))
            ],
            "A number is too large."),
        ["too large current"] = (
            manager => ((ChargerLoad)manager.Loads["Car"]).MaximumCurrent = decimal.MaxValue, "Load 'Car': A number is too large."),
        ["timing"] = (
            manager => manager.Timing.StartDelay = TimeSpan.FromDays(2),
            "Timing: StartDelay is 2.00:00:00. The duration must be from zero to one day."),
        ["timing of a load"] = (
            manager => manager.Loads["Car"].Timing = new TimingConfiguration { StopDelay = TimeSpan.FromMinutes(-1) },
            "Load 'Car', timing: StopDelay is -00:01:00. The duration must be from zero to one day."),
        ["currency"] = (
            manager => manager.Tariff.Currency = "Franken", "Tariff: Currency is 'Franken'. It must be a code of three letters, such as CHF, EUR or USD."),
        ["no price"] = (manager => manager.Tariff.ImportPrice = null, "Tariff: ImportPrice is missing."),
        ["no price of a window"] = (
            manager => manager.Tariff.Periods = [new TariffPeriodConfiguration { Windows = [new TariffWindowConfiguration()] }],
            "Tariff period 1, window 1: ImportPrice is missing."),
        ["no price of a window of the tariff"] = (
            manager => manager.Tariff.Windows = [new TariffWindowConfiguration { ImportPrice = 0.2m }, new TariffWindowConfiguration()],
            "Tariff window 2: ImportPrice is missing."),
        ["overlapping periods"] = (
            manager => manager.Tariff.Periods = [new TariffPeriodConfiguration { Name = "Winter", FromMonth = 10, ToMonth = 3 }, new TariffPeriodConfiguration { FromMonth = 3, ToMonth = 5 }],
            "Tariff: Periods overlap: period 1 'Winter' (1 Oct to 31 Mar) and period 2 (1 Mar to 31 May)."),
        ["day that does not exist"] = (
            manager => manager.Tariff.Periods = [new TariffPeriodConfiguration { FromMonth = 6, FromDay = 31 }],
            "Tariff: The first or last day does not exist in period 1 (31 Jun to 31 Dec)."),
        ["overlapping windows"] = (
            manager => manager.Tariff.Periods =
            [
                new TariffPeriodConfiguration
                {
                    Name = "Year",
                    Windows =
                    [
                        new TariffWindowConfiguration { From = new TimeOnly(7, 0), To = new TimeOnly(20, 0), ImportPrice = 0.3m },
                        new TariffWindowConfiguration { From = new TimeOnly(19, 0), To = new TimeOnly(22, 0), ImportPrice = 0.2m }
                    ]
                }
            ],
            "Tariff: Windows overlap in period 1 'Year' (1 Jan to 31 Dec): window 1 (Weekday, Saturday, SundayAndHoliday 07:00 to 20:00) "
            + "and window 2 (Weekday, Saturday, SundayAndHoliday 19:00 to 22:00).")
    };

    public static TheoryData<string> CaseNames => [.. Cases.Keys];

    [Theory]
    [MemberData(nameof(CaseNames))]
    public async Task WhenAnEntryIsInvalid_ThenTheStatusNamesItUntilItIsCorrected(string name)
    {
        // Arrange
        await using var host = new EnergyTestHost();
        host.Add("Vehicle", new TestVehicle());
        var (change, message) = Cases[name];
        var manager = host.CreateManager();
        change(manager);

        // Act
        await host.StartAsync(manager);

        // Assert
        Assert.Equal((ServiceStatus.Error, message), (manager.Status, manager.StatusMessage));
        Assert.Null(manager.Saving);
        Assert.DoesNotContain(host.Logger.Messages, entry => entry.Level == LogLevel.Error);

        // Act
        var valid = host.CreateManager();
        (manager.Site, manager.Circuits, manager.Loads, manager.Timing, manager.Tariff) =
            (valid.Site, valid.Circuits, valid.Loads, valid.Timing, valid.Tariff);
        manager.NotifyAbout = valid.NotifyAbout;
        await host.RunUpdateAsync(() => manager.ApplyConfigurationAsync(CancellationToken.None));

        // Assert
        Assert.Equal((ServiceStatus.Running, null), (manager.Status, manager.StatusMessage));
        Assert.NotNull(manager.Saving);
    }

    [Fact]
    public async Task WhenABatteryLevelIsRecordedInPercent_ThenTheStatusNamesTheBatteryUntilAnotherPathIsConfigured()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var start = host.Now.AddDays(-10);
        host.House
            .Record("/Inverter/BatteryPower", start, 0m).Record("/Inverter/BatteryLevel", start, 55m).Record("/Grid/BatteryLevel", start, 0.55m);
        var manager = host.CreateManager();
        manager.Site.Batteries = [CreateBattery(_ => { })];

        // Act
        await host.StartAsync(manager);

        // Assert
        Assert.Equal(
            (ServiceStatus.Error, "Battery 1: the recorded level of '/Inverter/BatteryLevel' is 55. It must be from 0 to 1, such as 0.55 for 55 %."),
            (manager.Status, manager.StatusMessage));
        Assert.Null(manager.Saving);

        // Act
        manager.Site.Batteries[0].LevelPath = "/Grid/BatteryLevel";
        await host.RunUpdateAsync(() => manager.ApplyConfigurationAsync(CancellationToken.None));

        // Assert
        Assert.Equal((ServiceStatus.Running, null), (manager.Status, manager.StatusMessage));
        Assert.NotNull(manager.Saving);
    }

    private static void AddVehicle(EnergyManager manager, Action<VehicleConfiguration> change)
    {
        var vehicle = new VehicleConfiguration { VehiclePath = "/Vehicle", Capacity = 60m };
        change(vehicle);
        ((ChargerLoad)manager.Loads["Car"]).Vehicles = new Dictionary<string, VehicleConfiguration> { ["Small"] = vehicle };
    }

    private static BatteryReference CreateBattery(Action<BatteryReference> change)
    {
        var battery = new BatteryReference
        {
            LevelPath = "/Inverter/BatteryLevel",
            PowerPath = "/Inverter/BatteryPower",
            Capacity = 10m,
            MaximumChargePower = 5000m,
            MaximumDischargePower = 5000m
        };
        change(battery);
        return battery;
    }
}
