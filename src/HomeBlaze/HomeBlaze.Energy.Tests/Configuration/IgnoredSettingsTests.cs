using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Tests.Testing.Graph;

namespace HomeBlaze.Energy.Tests.Configuration;

/// <summary>
/// An editor shows what it would lose of a configuration file before it saves.
/// </summary>
public class IgnoredSettingsTests
{
    private const string Json = """
        {
          "$type": "HomeBlaze.Energy.EnergyManager",
          "simulationStart": "2026-06-13",
          "site": {
            "gridMeters": [ { "path": "/Grid/Power", "b": 1 } ],
            "productionMeters": [ { "path": "/Inverter/Power", "c": 1 } ],
            "batteries": [
              {
                "levelPath": "/Inverter/BatteryLevel", "powerPath": "/Inverter/BatteryPower",
                "capacity": 10, "maximumChargePower": 5000, "maximumDischargePower": 5000, "d": 1
              }
            ],
            "e": 1
          },
          "circuits": { "Garage": { "maximumPower": 17000, "f": 1 } },
          "loads": { "Car": { "$type": "HomeBlaze.Energy.Loads.ChargerLoad", "chargerPath": "/Charger", "g": 1, "timing": { "h": 1 }, "vehicles": { "Small": { "vehiclePath": "/Vehicle", "capacity": 60, "n": 1 } } } },
          "timing": { "i": 1 },
          "tariff": {
            "importPrice": 0.3, "exportPrice": 0.1, "j": 1,
            "windows": [ { "from": "07:00", "to": "20:00", "importPrice": 0.3, "m": 1 } ],
            "periods": [ { "k": 1, "windows": [ { "from": "07:00", "to": "20:00", "importPrice": 0.3, "l": 1 } ] } ]
          }
        }
        """;

    private static readonly string[] UnknownPaths =
    [
        "site.e", "site.gridMeters[0].b", "site.productionMeters[0].c", "site.batteries[0].d", "circuits.Garage.f", "loads.Car.g",
        "loads.Car.timing.h", "loads.Car.vehicles.Small.n", "timing.i", "tariff.j", "tariff.periods[0].k", "tariff.periods[0].windows[0].l", "tariff.windows[0].m"
    ];

    [Fact]
    public async Task WhenTheFileHasUnknownKeys_ThenAllOfThemAreListedWithTheirPlace()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var manager = (EnergyManager)host.CreateSerializer().Deserialize(Json)!;

        // Act
        var ignored = host.CreateEditor(manager).GetIgnoredSettings();

        // Assert
        Assert.Equal(UnknownPaths.Order(), ignored.Order());
    }

    [Fact]
    public async Task WhenIgnoredSettingsAreDiscarded_ThenTheSavedConfigurationIsWithoutThemAndValid()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        host.House.Record("/Inverter/BatteryPower", host.Now.AddDays(-10), 0m).Record("/Inverter/BatteryLevel", host.Now.AddDays(-10), 0.5m);
        host.Add("Vehicle", new TestVehicle());
        var serializer = host.CreateSerializer();
        var manager = (EnergyManager)serializer.Deserialize(Json)!;
        await host.StartAsync(manager);
        Assert.Equal(ServiceStatus.Error, manager.Status);

        // Act
        host.CreateEditor(manager).DiscardIgnoredSettings();
        var saved = (EnergyManager)serializer.Deserialize(serializer.Serialize(manager))!;
        await host.RunUpdateAsync(() => manager.ApplyConfigurationAsync(CancellationToken.None));

        // Assert
        Assert.Empty(host.CreateEditor(manager).GetIgnoredSettings());
        Assert.Empty(host.CreateEditor(saved).GetIgnoredSettings());
        Assert.Equal((ServiceStatus.Running, null), (manager.Status, manager.StatusMessage));
    }

    [Fact]
    public async Task WhenTheManagerWasCreatedWithoutAFile_ThenNothingIsIgnored()
    {
        // Arrange
        await using var host = new EnergyTestHost();

        // Act
        var ignored = host.CreateEditor(host.CreateManager()).GetIgnoredSettings();

        // Assert
        Assert.Empty(ignored);
    }
}
