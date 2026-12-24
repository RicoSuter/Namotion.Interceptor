using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Blazor.Timelines;
using HomeBlaze.Energy.Blazor.Timelines.Stretches;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Results.Profiles;
using HomeBlaze.Energy.Simulation.House;
using static HomeBlaze.Energy.Blazor.Tests.Testing.TimelineDay;

namespace HomeBlaze.Energy.Blazor.Tests.Timelines;

public sealed class TimelineTextTests : IDisposable
{
    private const double Minute = 1d / 60d;

    private readonly CultureScope _culture = new();

    public void Dispose() => _culture.Dispose();

    [Fact]
    public void WhenACarFollowsTheSun_ThenItsNameSaysEverythingThatTheBlockShows()
    {
        // Arrange
        var results = Create([], [Charging(10, 13, 4100m, 7600m, LoadReasonKind.OnSurplus)], [Session(8, 18, null, (10, 13))]);

        // Act
        var (text, stretch) = (CreateText(results), Build(results).Right.Stretches[0]);

        // Assert
        Assert.Equal("4.1 to 7.6 kW", TimelineText.DescribeShortly(stretch));
        Assert.Equal("Charger left: Would have charged with 4.1 to 7.6 kW, 10:00 to 13:00, 17.6 kWh, from the sun", text.DescribeName(stretch));
        Assert.Equal("It followed the spare solar power.", text.DescribeReason(stretch));
    }

    [Theory]
    [InlineData(10100, 11000, "10.6 kW")]
    [InlineData(9800, 11000, "9.8 to 11 kW")]
    public void WhenTheRealPowerIsNearlyStill_ThenOnlyItsAverageIsShown(int minimum, int maximum, string expected)
    {
        // Arrange
        var results = Create([Charging(8, 9, minimum, maximum)], [], [Session(8, 18, (8, 9), null)]);

        // Act & Assert
        Assert.Equal(expected, TimelineText.DescribeShortly(Build(results).Left.Stretches[0]));
    }

    [Fact]
    public void WhenAReasonIsNotTheOnlyOne_ThenTheTextSaysSo()
    {
        // Arrange
        var results = Create(
            [],
            [Charging(10, 10 + 5 * Minute, 4100m, reason: LoadReasonKind.KeptRunning), Charging(10 + 5 * Minute, 13, 4100m, reason: LoadReasonKind.OnSurplus)],
            [Session(8, 18, null, (10, 13))]);

        // Act
        var reason = CreateText(results).DescribeReason(Build(results).Right.Stretches[0]);

        // Assert
        Assert.Equal("Most of the time: It followed the spare solar power.", reason);
    }

    [Fact]
    public void WhenTheLongestReasonTakesLessThanHalfOfTheTime_ThenTheTextDoesNotSayMost()
    {
        // Arrange: three reasons, of which none lasts long enough for its own stretch.
        var results = Create(
            [],
            [
                Charging(10, 10 + 10 * Minute, 4100m, reason: LoadReasonKind.KeptRunning),
                Charging(10 + 10 * Minute, 10 + 24 * Minute, 4100m, reason: LoadReasonKind.OnSurplus),
                Charging(10 + 24 * Minute, 10 + 36 * Minute, 4100m, reason: LoadReasonKind.OnBattery)
            ],
            [Session(8, 18, null, (10, 10 + 36 * Minute))]);

        // Act
        var reason = CreateText(results).DescribeReason(Assert.Single(Build(results).Right.Stretches));

        // Assert
        Assert.Equal("The longest of several reasons: It followed the spare solar power.", reason);
    }

    [Fact]
    public void WhenTheChargingPaused_ThenThePausesAreCounted()
    {
        // Arrange
        var results = Create(
            [],
            [
                Charging(10, 11, 4100m, reason: LoadReasonKind.OnSurplus),
                Idle(11, 11 + 12 * Minute, LoadReasonKind.WaitingForSurplus),
                Charging(11 + 12 * Minute, 12, 4100m, reason: LoadReasonKind.OnSurplus)
            ],
            [Session(8, 18, null, (10, 12))]);

        // Act & Assert
        Assert.Equal("It paused once, for 12 min.", TimelineText.DescribePauses(Build(results).Right.Stretches[0]));
    }

    [Fact]
    public void WhenARealCarStandsThere_ThenTheTextDoesNotInventAReason()
    {
        // Arrange
        var results = Create([Idle(8, 12), Charging(12, 13, 11000m), Idle(13, 18)], [], [Session(8, 18, (12, 13), null)]);

        // Act
        var (text, stretches) = (CreateText(results), Build(results).Left.Stretches);

        // Assert
        Assert.Equal(["Waits", "11 kW", "Full"], stretches.Select(TimelineText.DescribeShortly));
        Assert.Equal(
            [
                "The car was plugged in but did not charge. The recording does not say why.",
                null,
                "The car had stopped charging, so it was probably full."
            ],
            stretches.Select(stretch => text.DescribeReason(stretch)));
        Assert.Equal("Charger left: Probably full, 13:00 to 18:00", text.DescribeName(stretches[2]));
    }

    [Theory]
    [InlineData(true, "It already had all the energy that it probably needs.")]
    [InlineData(false, "It already had as much energy as it really got.")]
    public void WhenTheSimulatedCarIsFull_ThenItDoesNotWaitForTheSun(bool isOpen, string expected)
    {
        // Arrange
        var results = Create(
            [], [Charging(10, 12, 4100m, reason: LoadReasonKind.OnSurplus), Idle(12, 18, LoadReasonKind.WaitingForSurplus)], [Session(10, isOpen ? null : 18, null, (10, 12))]);

        // Act & Assert
        Assert.Equal(expected, CreateText(results).DescribeReason(Build(results).Right.Stretches[^1]));
    }

    [Fact]
    public void WhenAStretchIsNotOver_ThenItsNameSaysSo()
    {
        // Arrange
        var results = Create(
            [Charging(8, 9, 11000m)], [Idle(8, 9, LoadReasonKind.WaitingForSurplus)], [Session(8, null, (8, null), null, missingEnergy: 9000m)], to: 9);
        var (text, timeline) = (CreateText(results), Build(results));

        // Act
        var names = (text.DescribeName(timeline.Left.Stretches[0]), text.DescribeName(timeline.Right.Stretches[0]));

        // Assert
        Assert.Equal(("Charger left: Charging with 11 kW, since 08:00, 11 kWh, from the sun", "Charger left: Would wait, since 08:00"), names);
    }

    [Fact]
    public void WhenAStretchGoesOverMidnight_ThenItsTimeSaysSo()
    {
        // Arrange
        var results = Create(
            [Idle(20, 22), Charging(22, 24, 11000m), Charging(24, 25, 11000m), Idle(25, 38)], [], [Session(20, null, (22, 25), null)]);
        var text = CreateText(results);

        // Act
        var times = Build(results).Left.Stretches.Concat(Build(results, index: 2).Left.Stretches).Select(text.DescribeTime);

        // Assert
        Assert.Equal(["20:00 to 22:00", "22:00 to the next day", "from the day before to 01:00", "since 01:00"], times);
    }

    [Theory]
    [InlineData(-5d, "from the day before to 07:00")]
    [InlineData(0d, "from before 00:00 to 07:00")]
    public void WhenACarCameBeforeTheOldestDay_ThenItsStretchDoesNotBeginThere(double pluggedIn, string expected)
    {
        // Arrange: without the day before, because it is not kept anymore or the simulation begins.
        var results = Create([Idle(0, 7)], [], [Session(pluggedIn, 7, null, null)]);
        results = results with { From = At(2 * pluggedIn), DayProfiles = results.DayProfiles.RemoveAt(0) };

        // Act
        var stretch = Build(results, index: 0).Left.Stretches[0];

        // Assert
        Assert.True(stretch.BeganBefore);
        Assert.Equal(expected, CreateText(results).DescribeTime(stretch));
    }

    [Fact]
    public void WhenACarWasThereAtTheStart_ThenItsSimulatedChargingBeginsWithTheSimulation()
    {
        // Arrange
        var results = Create([Charging(0, 2, 11000m)], [Charging(0, 3, 4100m)], [Session(0, 7, (0, 2), (0, 3))]);
        results = results with { From = At(0), DayProfiles = results.DayProfiles.RemoveAt(0) };

        // Act
        var day = Build(results, index: 0);

        // Assert
        var text = CreateText(results);
        Assert.Equal("from before 00:00 to 02:00", text.DescribeTime(day.Left.Stretches[0]));
        Assert.Equal("00:00 to 03:00", text.DescribeTime(day.Right.Stretches[0]));
    }

    [Theory]
    [InlineData(-5)]
    [InlineData(0)]
    public void WhenTheOldestDayHasItsFirstValuesLater_ThenNobodyKnowsWhatTheCarDidBefore(double pluggedIn)
    {
        // Arrange: nothing was recorded until 03:00.
        var results = Create([Charging(3, 5, 11000m)], [], [Session(pluggedIn, 7, (3, 5), null)]);
        results = results with { From = At(2 * pluggedIn), DayProfiles = results.DayProfiles.RemoveAt(0) };

        // Act
        var stretch = Build(results, index: 0).Left.Stretches[0];

        // Assert
        Assert.False(stretch.BeganBefore);
        Assert.Equal("03:00 to 05:00", CreateText(results).DescribeTime(stretch));
    }

    [Theory]
    [InlineData(1000, 0, 0, "from the sun")]
    [InlineData(600, 300, 100, "mostly from the sun")]
    [InlineData(0, 600, 400, "mostly from the house battery")]
    [InlineData(300, 300, 400, "the largest part from the grid")]
    public void WhenTheEnergyHasSources_ThenTheLargestOneIsNamed(int sun, int battery, int grid, string expected)
    {
        // Arrange
        var results = Create([Charging(10, 12, 4100m, energy: new EnergySplit(sun, battery, grid))], [], [Session(10, 18, (10, 12), null)]);

        // Act & Assert
        Assert.EndsWith($", {expected}", CreateText(results).DescribeName(Build(results).Left.Stretches[0]), StringComparison.Ordinal);
    }

    [Fact]
    public void WhenTheLevelOfTheCarIsKnown_ThenTheDetailsHaveIt()
    {
        // Arrange: the minimum power after the fast one belongs to the same charging.
        var results = Create(
            [],
            [
                Charging(8, 8.5, 11000m, reason: LoadReasonKind.BelowMinimumLevel) with { LevelBefore = 0.201m, LevelAfter = 0.29m },
                Charging(8.5, 8.6, 4100m, reason: LoadReasonKind.BelowMinimumLevel) with { LevelBefore = 0.29m, LevelAfter = 0.309m },
                Idle(8.6, 18, LoadReasonKind.WaitingForSurplus) with { LevelBefore = 0.309m, LevelAfter = 0.309m }
            ],
            [Session(8, 18, null, (8, 8.6))]);

        // Act
        var stretches = Build(results).Right.Stretches;

        // Assert
        Assert.Equal(["From about 20% to about 31%.", "At about 31%."], stretches.Select(TimelineText.DescribeLevel));
        Assert.Equal("The car was below the level that it should always have.", CreateText(results).DescribeReason(stretches[0]));
        Assert.Null(TimelineText.DescribeLevel(Build(Create([Idle(8, 18)], [], [Session(8, 18, null, null)])).Left.Stretches[0]));
    }

    private static DayTimeline Build(SimulationComparison results, int index = 1) => DayTimelineBuilder.Create(results, index, []);

    private static TimelineText CreateText(SimulationComparison results)
    {
        var timeZone = new TimeZoneDisplayService();
        timeZone.SetResolved(TimeZonePreference.Automatic, TimeZoneInfo.Utc);
        return new TimelineText(timeZone, new Dictionary<string, string> { ["Left"] = "Charger left" }, "USD", hasBattery: true, results.AverageImportPrice);
    }
}
