using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Tests.Testing;
using HomeBlaze.Energy.Tests.Testing.Graph;
using Namotion.Interceptor;

namespace HomeBlaze.Energy.Tests.Configuration;

/// <summary>
/// Starts an energy manager with the examples of the user page, so that one it no longer accepts is found here and not by the reader who
/// copies it. The fenced examples are whole files, and the lines in the table of common changes belong into an entry of the first one.
/// </summary>
public partial class DocumentationExamplesTests
{
    [GeneratedRegex("```json\n(?<json>.*?)\n```", RegexOptions.Singleline)]
    private static partial Regex JsonFenceRegex();

    [GeneratedRegex(@"^\|[^|]+\| (?<entry>Next to `site`|`site`|`Wallbox`) \| `(?<line>[^`]+)` \|", RegexOptions.Multiline)]
    private static partial Regex ChangeRegex();

    [Fact]
    public async Task WhenTheFilesOfTheUserPageAreUsed_ThenTheManagerAcceptsEachOfThem()
    {
        // Arrange
        var files = await ReadFilesAsync();

        // Act
        var results = await StartAsync(files);

        // Assert
        Assert.Equal(3, files.Length);
        Assert.All(results, result => Assert.Equal((result.Example, ServiceStatus.Running, null, true), result));
    }

    [Fact]
    public async Task WhenALineOfTheUserPageIsAddedToTheFirstFile_ThenTheManagerAcceptsIt()
    {
        // Arrange
        var file = (await ReadFilesAsync())[0];
        var lines = ChangeRegex().Matches(await UserPage.ReadAsync());

        // Act
        var results = await StartAsync([.. lines.Select(line => AddLine(file, line.Groups["entry"].Value, line.Groups["line"].Value))]);

        // Assert
        Assert.Equal(9, lines.Count);
        Assert.All(results, result => Assert.Equal((result.Example, ServiceStatus.Running, null, true), result));
    }

    private static async Task<string[]> ReadFilesAsync() =>
        [.. JsonFenceRegex().Matches(await UserPage.ReadAsync()).Select(match => match.Groups["json"].Value)];

    private static async Task<List<(string Example, ServiceStatus Status, string? Message, bool HasSaving)>> StartAsync(string[] files)
    {
        await using var host = new EnergyTestHost();
        AddDevices(host);
        var results = new List<(string Example, ServiceStatus Status, string? Message, bool HasSaving)>();
        foreach (var file in files)
        {
            var manager = (EnergyManager)host.CreateSerializer().Deserialize(file, created: null, _ => { })!;
            await host.StartAsync(manager, $"Energy{results.Count}");
            results.Add((file, manager.Status, manager.StatusMessage, manager.Saving is not null));
        }

        return results;
    }

    private static string AddLine(string json, string entry, string line)
    {
        var file = JsonNode.Parse(json)!.AsObject();
        var target = entry switch
        {
            "`site`" => file["site"],
            "`Wallbox`" => file["loads"]!["Wallbox"],
            _ => file
        };
        foreach (var (name, value) in JsonNode.Parse($"{{ {line} }}")!.AsObject())
        {
            target![name] = value?.DeepClone();
        }

        return file.ToJsonString();
    }

    // The devices of the page in a house in which nothing happens.
    private static void AddDevices(EnergyTestHost host)
    {
        host.Add("Devices", new TestRoot
        {
            Children = new Dictionary<string, IInterceptorSubject>
            {
                ["GridMeter"] = new TestMeter(),
                ["Inverter"] = new TestMeter(),
                ["Battery"] = new TestMeter(),
                ["Wallbox"] = new TestCharger(),
                ["SecondWallbox"] = new TestCharger(),
                ["Car"] = new TestVehicle()
            }
        });

        var start = host.Now.AddDays(-10);
        host.House
            .Record("/Devices/GridMeter/Power", start, 500m)
            .Record("/Devices/Inverter/Power", start, 0m)
            .Record("/Devices/Battery/Power", start, 0m)
            .Record("/Devices/Battery/BatteryLevel", start, 0.5m);
        foreach (var charger in new[] { "/Devices/Wallbox", "/Devices/SecondWallbox" })
        {
            host.House.Record($"{charger}/ChargingPower", start, 0m).RecordPluggedIn($"{charger}/IsPluggedIn", start, false);
        }
    }
}
