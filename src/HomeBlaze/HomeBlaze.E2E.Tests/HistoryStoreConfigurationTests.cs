using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using HomeBlaze.E2E.Tests.Infrastructure;
using HomeBlaze.History.InMemory;

namespace HomeBlaze.E2E.Tests;

/// <summary>
/// Tests of the history store that the server under test runs with.
/// </summary>
public class HistoryStoreConfigurationTests
{
    // Of the motors in the pages and in the JSON files.
    private static readonly Regex SimulationInterval = new(@"SimulationInterval""?\s*[=:]\s*""?(?<interval>[\d:.]+)", RegexOptions.IgnoreCase);

    // A ring that overflows ends the coverage of the whole store at its oldest sample, so a motor that reached its speed
    // earlier has no history any more. The tests that need it then fail or pass depending on how long the run took before them.
    [Fact]
    public void WhenTheFastestMotorStepsForTheMaximumAge_ThenAValueThatDidNotChangeSinceIsStillInTheHistory()
    {
        // Arrange
        // The source, not the host's copy, which the host factory overwrites while a host of another test starts.
        var testData = TestDataSource.DirectoryPath;
        using var configuration = JsonDocument.Parse(File.ReadAllText(Path.Combine(testData, "History.json")));
        var maximumAge = TimeSpan.FromSeconds(configuration.RootElement.GetProperty("maxAgeSeconds").GetInt32());
        var fastestInterval = Directory.EnumerateFiles(testData, "*", SearchOption.AllDirectories)
            .Where(path => Path.GetExtension(path) is ".md" or ".json")
            .SelectMany(path => SimulationInterval.Matches(File.ReadAllText(path)))
            .Min(match => TimeSpan.Parse(match.Groups["interval"].Value, CultureInfo.InvariantCulture));

        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var now = start;
        var store = new InMemoryHistoryStore(
            priority: 100,
            maxPointsPerProperty: configuration.RootElement.GetProperty("maxPointsPerProperty").GetInt32(),
            maxAge: maximumAge,
            maxJsonSize: 8192,
            getUtcNow: () => now);
        store.Record("/steady/CurrentSpeed", start, 900, typeof(int));

        // Act
        while (now - start < maximumAge)
        {
            now += fastestInterval;
            store.Record("/fast/Energy", now, (now - start).TotalHours, typeof(double));
        }

        // Assert
        Assert.Equal(900, store.GetSampleAtOrBefore("/steady/CurrentSpeed", now.AddTicks(-1))?.Number);
    }
}
