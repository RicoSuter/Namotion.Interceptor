using System.Collections.Immutable;
using System.Globalization;
using HomeBlaze.Energy.Blazor.Days;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Blazor.Timelines;
using HomeBlaze.Energy.Results.Profiles;

namespace HomeBlaze.Energy.Blazor.Tests.Days;

public sealed class DayChartBuilderTests : IDisposable
{
    private static readonly DateOnly Day = new(2026, 5, 19);
    private static readonly Dictionary<string, string> Names = new() { ["Left"] = "Charger left" };

    private readonly CultureScope _culture = new();

    public void Dispose() => _culture.Dispose();

    [Fact]
    public void WhenADayIsCharted_ThenTheSunTheHouseEveryCarAndTheBatteryAreShown()
    {
        // Act
        var charts = Create(TestResults.Profile(Day), hasBattery: true);

        // Assert
        Assert.Equal(
            ["Sun and house without the cars, in kW", "Charger left, in kW", "Charge of the house battery, in %"],
            charts.Select(chart => chart.Title));
        Assert.Equal(["Sun", "What really happened", "With the energy manager"], charts[1].Data.Lines.Select(line => line.Label));
        Assert.Equal((5d, 5d), (charts[0].Maximum, charts[1].Maximum));
        Assert.Equal(4.14, charts[1].Data.Lines[2].Runs.SelectMany(run => run).Max(point => point.Number));
    }

    [Fact]
    public void WhenNothingWasRecordedInTheEvening_ThenTheLinesEndThere()
    {
        // Act
        var chart = Create(TestResults.Profile(Day), hasBattery: true)[0];

        // Assert
        var run = Assert.Single(chart.Data.Lines[0].Runs);
        Assert.Equal(new DateTimeOffset(2026, 5, 19, 19, 55, 0, TimeSpan.Zero), run[^1].Timestamp);
        Assert.Equal(new DateTimeOffset(2026, 5, 19, 23, 59, 59, TimeSpan.Zero), chart.Data.To);
    }

    [Fact]
    public void WhenTheHouseHasNoBattery_ThenThereIsNoChartOfIt()
    {
        // Act & Assert
        Assert.Equal(2, Create(TestResults.Profile(Day), hasBattery: false).Length);
    }

    [Fact]
    public void WhenADayIsCharted_ThenEveryChartIsSummedUpInASentence()
    {
        // Act
        var summaries = Create(TestResults.Profile(Day), hasBattery: true).Select(chart => chart.Summary);

        // Assert
        Assert.Equal(
        [
            "Sun: up to about 4 kW, between about 10:00 and 16:00. House without the cars: up to about 500 W.",
            "Charger left: really between about 08:00 and 09:00, with the energy manager between about 11:00 and 12:00.",
            "House battery: really between 0% and 79%, with the energy manager between 0% and 79%."
        ], summaries);
    }

    [Fact]
    public void WhenNoCarChargesAndNothingIsRecorded_ThenTheSummariesSaySo()
    {
        // Arrange: only standby, and a day without any value.
        var day = TestResults.Profile(Day);
        var idle = day with { WithManager = day.WithManager with { Loads = [new LoadProfile("Left", [.. day.PvPower.Select(_ => 20f)], [])] } };
        var empty = day with { PvPower = [.. day.PvPower.Select(_ => float.NaN)], BaseLoad = [.. day.PvPower.Select(_ => float.NaN)] };

        // Act & Assert
        Assert.Equal(
            "Charger left: really between about 08:00 and 09:00, with the energy manager not at all.", Create(idle, hasBattery: false)[1].Summary);
        Assert.Equal("Sun: nothing recorded. House without the cars: nothing recorded.", Create(empty, hasBattery: false)[0].Summary);
    }

    private static ImmutableArray<DayChartData> Create(DayProfile profile, bool hasBattery) =>
        DayChartBuilder.Create(profile, ActiveTime.Create(TestResults.Create()), TimeZoneInfo.Utc, Names, hasBattery, time => time.ToString("HH:mm", CultureInfo.InvariantCulture));
}
