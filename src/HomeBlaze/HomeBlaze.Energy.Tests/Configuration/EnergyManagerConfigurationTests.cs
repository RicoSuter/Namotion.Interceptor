using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Loads.Vehicles;
using HomeBlaze.Energy.Tariffs;
using HomeBlaze.Energy.Tests.Testing.Graph;
using HomeBlaze.Services;
using Microsoft.Extensions.DependencyInjection;

namespace HomeBlaze.Energy.Tests.Configuration;

public class EnergyManagerConfigurationTests
{
    private const string Json = """
        {
          "$type": "HomeBlaze.Energy.EnergyManager",
          "title": "House",
          "simulationStart": "2026-06-01",
          "site": {
            "gridMeters": [ { "path": "/Grid/Power" } ],
            "productionMeters": [ { "path": "/Inverter/Power", "isInverted": true } ],
            "productionIncludesBattery": false,
            "batteries": [
              {
                "levelPath": "/Inverter/BatteryLevel", "powerPath": "/Inverter/BatteryPower", "isInverted": true, "capacity": 10,
                "reserveLevel": 0.1, "maximumChargePower": 5000, "maximumDischargePower": 4000, "roundTripEfficiency": 0.95
              }
            ],
            "priorityLevel": 0.5, "bufferLevel": 0.8, "bufferStartLevel": 0.9, "residualPower": 50, "voltage": 240
          },
          "circuits": {
            "House": { "maximumPower": 17000 },
            "Cars": { "parent": "House", "maximumCurrent": 16, "isEnforcedByDevices": true }
          },
          "loads": {
            "Car": {
              "$type": "HomeBlaze.Energy.Loads.ChargerLoad",
              "chargerPath": "/Charger", "phases": 1, "maximumCurrent": 13, "reportingDelay": "00:04:00", "mode": "Normal", "priority": 2,
              "circuit": "Cars", "allowance": 200, "whenNoSurplus": "Minimum", "timing": { "startDelay": "00:01:00" },
              "vehicles": { "Small": { "vehiclePath": "/Vehicle", "capacity": 60, "minimumLevel": 0.4, "efficiency": 0.8 } },
              "whenUnknown": "Fast", "vehicleSelection": { "name": "Small", "selectedAt": "2026-06-01T10:00:00+00:00" }
            }
          },
          "timing": { "startDelay": "00:02:00", "stopDelay": "00:03:00" },
          "tariff": {
            "currency": "CHF",
            "importPrice": 0.3,
            "exportPrice": 0.1,
            "windows": [ { "from": "22:00", "to": "06:00", "importPrice": 0.2 } ],
            "periods": [
              {
                "name": "Winter", "fromMonth": 10, "toMonth": 3, "importPrice": 0.4, "exportPrice": 0.11,
                "windows": [ { "days": "Weekday, Saturday", "from": "07:00", "to": "20:00:00", "importPrice": 0.35, "exportPrice": 0.12 } ]
              }
            ],
            "holidays": [ "2026-12-25" ]
          }
        }
        """;

    [Fact]
    public void WhenAConfigurationIsRead_ThenAllSettingsAreThere()
    {
        // Act
        var manager = Deserialize(Json);

        // Assert
        Assert.Equal(("House", new DateOnly(2026, 6, 1)), (manager.Title, manager.SimulationStart));
        Assert.Equal(("/Inverter/Power", true), (manager.Site.ProductionMeters.Single().Path, manager.Site.ProductionMeters.Single().IsInverted));
        Assert.Equal((false, 0.5m, 0.8m, 0.9m, 50m, 240m),
            (manager.Site.ProductionIncludesBattery, manager.Site.PriorityLevel, manager.Site.BufferLevel, manager.Site.BufferStartLevel, manager.Site.ResidualPower, manager.Site.Voltage));

        var battery = manager.Site.Batteries.Single();
        Assert.Equal(("/Inverter/BatteryLevel", "/Inverter/BatteryPower", true), (battery.LevelPath, battery.PowerPath, battery.IsInverted));
        Assert.Equal((10m, 0.1m, 5000m, 4000m, 0.95m),
            (battery.Capacity, battery.ReserveLevel, battery.MaximumChargePower, battery.MaximumDischargePower, battery.RoundTripEfficiency));

        Assert.Equal((17000m, null), (manager.Circuits["House"].MaximumPower, manager.Circuits["House"].Parent));
        Assert.Equal(("House", 16m, true),
            (manager.Circuits["Cars"].Parent, manager.Circuits["Cars"].MaximumCurrent, manager.Circuits["Cars"].IsEnforcedByDevices));

        var load = Assert.IsType<ChargerLoad>(manager.Loads["Car"]);
        Assert.Equal(("/Charger", 1, 13m, TimeSpan.FromMinutes(4)), (load.ChargerPath, load.Phases, load.MaximumCurrent, load.ReportingDelay));
        Assert.Equal((FlexibleLoadMode.Normal, 2, "Cars", 200m, WhenNoSurplus.Minimum),
            (load.Mode, load.Priority, load.Circuit, load.Allowance, load.WhenNoSurplus));
        var vehicle = load.Vehicles["Small"];
        Assert.Equal(("/Vehicle", 60m, 0.4m, 0.8m), (vehicle.VehiclePath, vehicle.Capacity, vehicle.MinimumLevel, vehicle.Efficiency));
        Assert.Equal((WhenUnknown.Fast, new VehicleSelection { Name = "Small", SelectedAt = new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero) }),
            (load.WhenUnknown, load.VehicleSelection));
        Assert.Equal((TimeSpan.FromMinutes(1), null), (load.Timing!.StartDelay, load.Timing.StopDelay));
        Assert.Equal((TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(3), null),
            (manager.Timing.StartDelay, manager.Timing.StopDelay, manager.Timing.ChangeInterval));

        var period = manager.Tariff.Periods.Single();
        var window = period.Windows.Single();
        Assert.Equal(("CHF", 0.3m, 0.1m, new DateOnly(2026, 12, 25)), (manager.Tariff.Currency, manager.Tariff.ImportPrice, manager.Tariff.ExportPrice, manager.Tariff.Holidays.Single()));
        Assert.Equal(("Winter", 10, 1, 3, 31), (period.Name, period.FromMonth, period.FromDay, period.ToMonth, period.ToDay));
        Assert.Equal((0.4m, 0.11m), (period.ImportPrice, period.ExportPrice));
        Assert.Equal((new TimeOnly(22, 0), 0.2m), (manager.Tariff.Windows.Single().From, manager.Tariff.Windows.Single().ImportPrice));
        Assert.Equal((TariffDays.Weekday | TariffDays.Saturday, new TimeOnly(7, 0), new TimeOnly(20, 0), 0.35m, 0.12m),
            (window.Days, window.From, window.To, window.ImportPrice, window.ExportPrice));
    }

    [Fact]
    public void WhenAConfigurationIsWrittenAndReadAgain_ThenItIsTheSame()
    {
        // Arrange
        var serializer = CreateSerializer();
        var written = serializer.Serialize((EnergyManager)serializer.Deserialize(Json)!);

        // Act
        var again = serializer.Serialize((EnergyManager)serializer.Deserialize(written)!);

        // Assert: results are no configuration.
        Assert.Equal(written, again);
        Assert.Contains("\"$type\": \"HomeBlaze.Energy.Loads.ChargerLoad\"", written);
        Assert.Contains("\"importPrice\": 0.35", written);
        Assert.Contains("\"selectedAt\"", written);
        Assert.DoesNotContain("assumedVehicle", written);
        Assert.DoesNotContain("simulatedPower", written);
        Assert.DoesNotContain("withManager", written);
    }

    [Fact]
    public void WhenSettingsAreMissing_ThenTheyHaveTheirDefaults()
    {
        // Act
        var manager = Deserialize("""
            {
              "$type": "HomeBlaze.Energy.EnergyManager",
              "site": { "batteries": [ {} ] },
              "loads": { "Car": { "$type": "HomeBlaze.Energy.Loads.ChargerLoad", "vehicles": { "Small": {} } } },
              "tariff": { "periods": [ { "windows": [ {} ] } ] }
            }
            """);

        // Assert
        var (site, battery, load) = (manager.Site, manager.Site.Batteries.Single(), (ChargerLoad)manager.Loads["Car"]);
        Assert.Equal(
            (true, 0.4m, 1m, 1m, 100m, 230m),
            (site.ProductionIncludesBattery, site.PriorityLevel, site.BufferLevel, site.BufferStartLevel, site.ResidualPower, site.Voltage));
        Assert.Equal((null, 0m, 0.9m), (battery.Capacity, battery.ReserveLevel, battery.RoundTripEfficiency));
        Assert.Equal((3, null, TimeSpan.FromMinutes(3)), (load.Phases, load.MaximumCurrent, load.ReportingDelay));
        var vehicle = load.Vehicles["Small"];
        Assert.Equal((null, 0.3m, 0.9m), (vehicle.Capacity, vehicle.MinimumLevel, vehicle.Efficiency));
        Assert.Equal((WhenUnknown.SurplusOnly, null), (load.WhenUnknown, load.VehicleSelection));
        Assert.Equal((FlexibleLoadMode.Optimize, 1, 0m, WhenNoSurplus.Off, null), (load.Mode, load.Priority, load.Allowance, load.WhenNoSurplus, load.Timing));
        var period = manager.Tariff.Periods.Single();
        Assert.Equal((1, 1, 12, 31), (period.FromMonth, period.FromDay, period.ToMonth, period.ToDay));
        Assert.Equal((null, null), (period.ImportPrice, period.ExportPrice));
        Assert.Empty(manager.Tariff.Windows);
        Assert.Equal(TariffDays.Weekday | TariffDays.Saturday | TariffDays.SundayAndHoliday, period.Windows.Single().Days);
        Assert.Null(manager.Tariff.Currency);
        Assert.Empty(manager.Circuits);
    }

    [Fact]
    public void WhenAConfigurationHoldsExplicitNulls_ThenItHasTheDefaults()
    {
        // Act
        var manager = Deserialize("""
            {
              "$type": "HomeBlaze.Energy.EnergyManager", "site": null, "circuits": null, "loads": null, "timing": null, "tariff": null
            }
            """);

        // Assert
        Assert.Equal((0, 0, 0), (manager.Site.GridMeters.Length, manager.Circuits.Count, manager.Loads.Count));
        Assert.Equal((null, null), (manager.Timing.StartDelay, manager.Tariff.ImportPrice));
    }

    private static EnergyManager Deserialize(string json) => Assert.IsType<EnergyManager>(CreateSerializer().Deserialize(json));

    private static ConfigurableSubjectSerializer CreateSerializer() => new EnergyTestHost().CreateSerializer();
}
