using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Tests.Testing.Graph;

namespace HomeBlaze.Energy.Tests.Configuration;

/// <summary>
/// A misspelled setting in the configuration file must show in the status, because the rest of the file alone gives a plausible but wrong result.
/// </summary>
public class MisspelledSettingTests
{
    private const string Json = """
        {
          "$type": "HomeBlaze.Energy.EnergyManager",
          "simulationStart": "2026-06-13",
          "site": {
            "gridMeters": [ { "path": "/Grid/Power", "isInverted": false } ],
            "productionMeters": [ { "path": "/Inverter/Power" } ],
            "priorityLevel": 0.4
          },
          "circuits": { "House": { "maximumPower": 17000 } },
          "loads": { "Car": { "$type": "HomeBlaze.Energy.Loads.ChargerLoad", "chargerPath": "/Charger", "mode": "Optimize", "timing": { "stopDelay": "00:05:00" } } },
          "timing": { "startDelay": "00:05:00" },
          "tariff": {
            "importPrice": 0.3, "exportPrice": 0.1,
            "periods": [ { "name": "Year", "windows": [ { "from": "07:00", "to": "20:00", "importPrice": 0.3 } ] } ]
          }
        }
        """;

    private const string UnknownEnd = " Correct or remove it in the configuration file.";

    [Theory]
    [InlineData("\"priorityLevel\"", "\"priortyLevel\"", "Site: unknown setting 'priortyLevel'." + UnknownEnd)]
    [InlineData("\"isInverted\"", "\"isInvertd\"", "Grid meter 1: unknown setting 'isInvertd'." + UnknownEnd)]
    [InlineData("\"path\": \"/Inverter/Power\"", "\"path\": \"/Inverter/Power\", \"a\": 1, \"b\": 2", "Production meter 1: unknown setting 'a', 'b'." + UnknownEnd)]
    [InlineData("\"priorityLevel\"", "\"batteries\": [ { \"reservLevel\": 0.2 } ], \"priorityLevel\"", "Battery 1: unknown setting 'reservLevel'." + UnknownEnd)]
    [InlineData("\"maximumPower\"", "\"maximumPowr\"", "Circuit 'House': unknown setting 'maximumPowr'." + UnknownEnd)]
    [InlineData("\"mode\"", "\"priorty\"", "Load 'Car': unknown setting 'priorty'." + UnknownEnd)]
    [InlineData("\"mode\"", "\"vehicles\": { \"Small\": { \"capacty\": 60 } }, \"mode\"", "Load 'Car', car 'Small': unknown setting 'capacty'." + UnknownEnd)]
    [InlineData("\"stopDelay\"", "\"stopDelai\"", "Load 'Car', timing: unknown setting 'stopDelai'." + UnknownEnd)]
    [InlineData("\"startDelay\"", "\"startDelai\"", "Timing: unknown setting 'startDelai'." + UnknownEnd)]
    [InlineData("\"exportPrice\"", "\"exportPrise\"", "Tariff: unknown setting 'exportPrise'." + UnknownEnd)]
    [InlineData("\"name\"", "\"nmae\"", "Tariff period 1: unknown setting 'nmae'." + UnknownEnd)]
    [InlineData("\"to\"", "\"til\"", "Tariff period 1, window 1: unknown setting 'til'." + UnknownEnd)]
    public async Task WhenTheFileHasATypo_ThenTheStatusNamesItUntilItIsCorrected(string correct, string typo, string message)
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var serializer = host.CreateSerializer();
        var json = Json.Replace(correct, typo);
        Assert.NotEqual(Json, json);

        // Act
        var manager = (EnergyManager)serializer.Deserialize(json, created: null, _ => { })!;
        await host.StartAsync(manager);

        // Assert
        Assert.Equal((ServiceStatus.Error, message), (manager.Status, manager.StatusMessage));
        Assert.Null(manager.Saving);

        // Act: the storage reads a changed file again and applies it.
        serializer.ReplaceConfiguration(manager, Json, _ => { });
        await host.RunUpdateAsync(() => manager.ApplyConfigurationAsync(CancellationToken.None));

        // Assert
        Assert.Equal((ServiceStatus.Running, null), (manager.Status, manager.StatusMessage));
        Assert.InRange(manager.Saving!.Value, 4.3m, 4.416m);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // created in the UI
    public async Task WhenARunningManagerGetsAFileWithATypo_ThenItDoesNotGoOnWithTheOldValue(bool isFromFile)
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var serializer = host.CreateSerializer();
        var manager = await host.StartAsync(isFromFile ? (EnergyManager)serializer.Deserialize(Json)! : host.CreateManager());

        // Act
        serializer.ReplaceConfiguration(manager, Json.Replace("\"mode\"", "\"priorty\""), _ => { });
        await host.RunUpdateAsync(() => manager.ApplyConfigurationAsync(CancellationToken.None));

        // Assert
        Assert.Equal((ServiceStatus.Error, "Load 'Car': unknown setting 'priorty'." + UnknownEnd), (manager.Status, manager.StatusMessage));
    }

    [Fact]
    public async Task WhenTheManagerIsSaved_ThenTheUnknownSettingStays()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var serializer = host.CreateSerializer();
        var manager = (EnergyManager)serializer.Deserialize(Json.Replace("\"mode\"", "\"priorty\""))!;
        await host.StartAsync(manager);

        // Act
        var written = serializer.Serialize(manager);
        await host.RunUpdateAsync(() => manager.ApplyConfigurationAsync(CancellationToken.None));

        // Assert
        Assert.Contains("\"priorty\": \"Optimize\"", written);
        Assert.Equal("Load 'Car': unknown setting 'priorty'." + UnknownEnd, manager.StatusMessage);
    }
}
