using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Blazor.Timelines;
using HomeBlaze.Energy.Blazor.Timelines.Stretches;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Results.Profiles;
using HomeBlaze.Energy.Simulation.House;
using static HomeBlaze.Energy.Blazor.Tests.Testing.TimelineDay;

namespace HomeBlaze.Energy.Blazor.Tests.Timelines;

public class DayTimelineBuilderTests
{
    private const double Minute = 1d / 60d;

    [Fact]
    public void WhenADayIsSimulated_ThenTheRealColumnIsLeftAndTheOneWithTheManagerRight()
    {
        // Arrange: 22 kWh from the grid at once, or 20 kWh from the sun.
        var results = Create(
            [Charging(8, 10, 11000m, energy: new EnergySplit(2000m, 0m, 20000m)), Idle(10, 18)],
            [Idle(8, 10, LoadReasonKind.WaitingForSurplus), Charging(10, 15, 4000m, reason: LoadReasonKind.OnSurplus), Idle(15, 18, LoadReasonKind.OnSurplus)],
            [Session(8, 18, (8, 10), (10, 15))]);

        // Act
        var timeline = Build(results);

        // Assert
        Assert.Equal(("What really happened", true), (timeline.Left.Title, timeline.Left.IsReal));
        Assert.Equal(("With the energy manager", false), (timeline.Right.Title, timeline.Right.IsReal));
        Assert.Equal([(StretchKind.Charging, 8d, 10d), (StretchKind.Full, 10d, 18d)], Describe(timeline.Left));
        Assert.Equal([(StretchKind.Waiting, 8d, 10d), (StretchKind.Charging, 10d, 15d), (StretchKind.Full, 15d, 18d)], Describe(timeline.Right));
        Assert.Equal((22000m, 6.2m), (timeline.Left.Energy.Total, timeline.Left.Cost));
        Assert.Equal((20000m, 2m), (timeline.Right.Energy.Total, timeline.Right.Cost));
        Assert.Equal((0.091m, 1m), (decimal.Round(timeline.Left.SunShare!.Value, 3), timeline.Right.SunShare));
    }

    [Fact]
    public void WhenAReasonLastsOnlyShortly_ThenItBelongsToTheStretchAroundIt()
    {
        // Arrange: 5 min at the start and 10 min in between have other reasons.
        var results = Create(
            [],
            [
                Charging(10, 10 + 5 * Minute, 4100m, reason: LoadReasonKind.KeptRunning),
                Charging(10 + 5 * Minute, 12, 4100m, 7600m, LoadReasonKind.OnSurplus),
                Charging(12, 12 + 10 * Minute, 4100m, reason: LoadReasonKind.OnGridAllowance),
                Charging(12 + 10 * Minute, 13, 5500m, reason: LoadReasonKind.OnSurplus)
            ],
            [Session(10, 18, null, (10, 13))]);

        // Act
        var stretch = Assert.Single(Build(results).Right.Stretches);

        // Assert
        Assert.Equal((At(10), At(13), 4100m, 7600m), (stretch.From, stretch.To, stretch.MinimumPower, stretch.MaximumPower));
        Assert.Equal((LoadReasonKind.OnSurplus, true), (stretch.MainReason, stretch.HasOtherReasons));
    }

    [Fact]
    public void WhenAnotherReasonLasts_ThenItIsAnotherStretch()
    {
        // Arrange
        var results = Create(
            [],
            [Charging(10, 12, 4100m, reason: LoadReasonKind.OnSurplus), Charging(12, 13, 4100m, reason: LoadReasonKind.KeptAtMinimum)],
            [Session(10, 18, null, (10, 13))]);

        // Act
        var stretches = Build(results).Right.Stretches;

        // Assert
        Assert.Equal([(LoadReasonKind.OnSurplus, false), (LoadReasonKind.KeptAtMinimum, false)], stretches.Select(stretch => (stretch.MainReason!.Value, stretch.HasOtherReasons)));
    }

    [Theory]
    [InlineData(10000, 1)]
    [InlineData(5500, 2)]
    public void WhenTheRealPowerChanges_ThenOnlyAClearChangeIsAnotherStretch(int power, int count)
    {
        // Arrange
        var results = Create([Charging(8, 9, 11000m), Charging(9, 10, power)], [], [Session(8, 18, (8, 10), null)]);

        // Act & Assert
        Assert.Equal(count, Build(results).Left.Stretches.Length);
    }

    [Fact]
    public void WhenTheSunComesAndGoes_ThenThePartsHaveEveryPauseAndTheStretchesOnlyTheLongOnes()
    {
        // Arrange: charging for 10 min and waiting for 10 min, three times, and then a pause of an hour.
        var results = Create(
            [],
            [
                Charging(10, 10 + 10 * Minute, 4100m, reason: LoadReasonKind.OnSurplus),
                Idle(10 + 10 * Minute, 10 + 20 * Minute, LoadReasonKind.WaitingForSurplus),
                Charging(10 + 20 * Minute, 10 + 30 * Minute, 5500m, reason: LoadReasonKind.OnSurplus),
                Idle(10 + 30 * Minute, 10 + 40 * Minute, LoadReasonKind.WaitingForSurplus),
                Charging(10 + 40 * Minute, 10 + 50 * Minute, 4800m, reason: LoadReasonKind.OnSurplus),
                Idle(10 + 50 * Minute, 11 + 50 * Minute, LoadReasonKind.WaitingForSurplus),
                Charging(11 + 50 * Minute, 14, 6000m, reason: LoadReasonKind.OnSurplus)
            ],
            [Session(10, 18, null, (10, 14))]);

        // Act
        var column = Build(results).Right;
        var timeline = column.Stretches;

        // Assert
        Assert.Equal(7, column.Parts.Length);
        Assert.Equal([StretchKind.Charging, StretchKind.Waiting, StretchKind.Charging], timeline.Select(stretch => stretch.Kind));
        Assert.Equal((2, 30, 4100m, 5500m), (timeline[0].PauseCount, (int)timeline[0].ChargingTime.TotalMinutes, timeline[0].MinimumPower, timeline[0].MaximumPower));
    }

    [Fact]
    public void WhenAChargingPausesSeveralTimesUntilItEnds_ThenTheTimelineHasOneStretch()
    {
        // Arrange
        var results = Create(
            [],
            [.. Enumerable.Range(0, 5).Select(index => index % 2 == 0
                ? Charging(10 + index * 0.25, 10.25 + index * 0.25, 4100m, reason: LoadReasonKind.OnSurplus)
                : Idle(10 + index * 0.25, 10.25 + index * 0.25, LoadReasonKind.WaitingForSurplus))],
            [Session(10, 11.25, null, (10, 11.25))]);

        // Act & Assert
        Assert.Equal(2, Assert.Single(Build(results).Right.Stretches).PauseCount);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void WhenADayIsUnsteady_ThenNoPeriodIsLostAndNoStretchIsTooShort(int seed)
    {
        // Arrange: a change every 1 to 40 min.
        var random = new Random(seed);
        LoadReasonKind[] reasons = [LoadReasonKind.OnSurplus, LoadReasonKind.OnBattery, LoadReasonKind.KeptAtMinimum, LoadReasonKind.KeptRunning];
        var periods = new List<LoadPeriod>();
        for (var hour = 0d; hour < 23;)
        {
            var end = hour + random.Next(1, 40) * Minute;
            periods.Add(random.Next(3) == 0
                ? Idle(hour, end, LoadReasonKind.WaitingForSurplus)
                : Charging(hour, end, random.Next(4000, 11000), reason: reasons[random.Next(reasons.Length)]));
            hour = end;
        }

        var results = Create([], [.. periods], [Session(0, 24, null, (0, 23), missingEnergy: 1000m)]);

        // Act
        var column = Build(results).Right;

        // Assert
        foreach (var (detail, stretches) in new[] { (StretchDetail.Parts, column.Parts), (StretchDetail.Timeline, column.Stretches) })
        {
            Assert.Equal(periods, stretches.SelectMany(stretch => stretch.Periods));
            Assert.All(stretches.Zip(stretches.Skip(1)), pair => Assert.True(
                (pair.First.Kind, pair.Second.Kind) != (StretchKind.Charging, StretchKind.Charging)
                || (pair.First.To - pair.First.From >= detail.MinimumDuration && pair.Second.To - pair.Second.From >= detail.MinimumDuration)));
        }
    }

    [Fact]
    public void WhenTwoCarsFollowEachOther_ThenTheirChargingIsNotCombined()
    {
        // Arrange
        var results = Create(
            [Charging(8, 9, 11000m), Charging(9, 10, 11000m)], [], [Session(8, 9, (8, 9), null), Session(9, 18, (9, 10), null)]);

        // Act & Assert
        Assert.Equal(2, Build(results).Left.Stretches.Length);
    }

    [Fact]
    public void WhenTheCarStopsOnceAndChargesAgain_ThenOnlyTheEndIsFull()
    {
        // Arrange
        var results = Create([Charging(8, 9, 11000m), Idle(9, 12), Charging(12, 13, 11000m), Idle(13, 18)], [], [Session(8, 18, (8, 13), null)]);

        // Act & Assert
        Assert.Equal([StretchKind.Charging, StretchKind.Waiting, StretchKind.Charging, StretchKind.Full], Build(results).Left.Stretches.Select(stretch => stretch.Kind));
    }

    [Theory]
    [InlineData(20, StretchKind.Waiting)]
    [InlineData(30, StretchKind.Full)]
    public void WhenARealCarIsStillPluggedIn_ThenItIsOnlyFullWhenItHasStoppedForHalfAnHour(int minutes, object kind)
    {
        // Arrange
        var now = 9 + minutes * Minute;
        var results = Create([Charging(8, 9, 11000m), Idle(9, now)], [], [Session(8, null, (8, 9), null)], to: now);

        // Act
        var last = Build(results).Left.Stretches[^1];

        // Assert
        Assert.Equal((kind, true), (last.Kind, last.IsOngoing));
    }

    [Fact]
    public void WhenTheCarWouldLeaveWithLess_ThenItWaitsUntilTheEnd()
    {
        // Arrange
        var results = Create(
            [], [Charging(10, 12, 4100m, reason: LoadReasonKind.OnSurplus), Idle(12, 18, LoadReasonKind.WaitingForSurplus)], [Session(10, 18, null, (10, 12), missingEnergy: 3000m)]);

        // Act & Assert
        Assert.Equal(StretchKind.Waiting, Build(results).Right.Stretches[^1].Kind);
    }

    [Fact]
    public void WhenACarChargesOverMidnight_ThenBothDaysKnowThatTheStretchGoesOn()
    {
        // Arrange
        var results = Create(
            [Idle(20, 22), Charging(22, 24, 11000m), Charging(24, 25, 11000m), Idle(25, 31)], [], [Session(20, 31, (22, 25), null)]);

        // Act
        var (first, second) = (Build(results).Left.Stretches, Build(results, index: 2).Left.Stretches);

        // Assert
        Assert.Equal([(false, false), (false, true)], first.Select(stretch => (stretch.BeganBefore, stretch.ContinuesAfter)));
        Assert.Equal([(true, false), (false, false)], second.Select(stretch => (stretch.BeganBefore, stretch.ContinuesAfter)));
    }

    [Fact]
    public void WhenNothingWasRecorded_ThenTheGapIsKnownAndEndsTheStretch()
    {
        // Arrange: nothing for an hour, and for 5 min.
        var results = Create([Charging(8, 9, 11000m), Charging(10, 11, 11000m)], [], [Session(8, 18, (8, 11), null)]);
        var profile = results.DayProfiles[1];
        var power = profile.PvPower.ToArray();
        Array.Fill(power, float.NaN, 9 * 12, 12);
        power[14 * 12] = float.NaN;
        results = results with { DayProfiles = results.DayProfiles.SetItem(1, profile with { PvPower = [.. power] }) };

        // Act
        var timeline = Build(results);

        // Assert
        Assert.Equal((At(9), At(10)), Assert.Single(timeline.Gaps));
        Assert.Equal(2, timeline.Left.Stretches.Length);
    }

    [Fact]
    public void WhenNoCarWasPluggedIn_ThenTheDayHasNoLoadsAndNoCost()
    {
        // Act
        var timeline = Build(Create([], [], []));

        // Assert
        Assert.Empty(timeline.LoadIds);
        Assert.Equal((null, 0m), (timeline.Left.SunShare, timeline.Left.Cost));
    }

    [Fact]
    public void WhenAChargerIsHidden_ThenNeitherItsStretchesNorItsEnergyAreShown()
    {
        // Arrange
        var results = CreateForLoads(
            new() { ["Left"] = [Charging(8, 9, 11000m)], ["Right"] = [Charging(8, 9, 5000m)] },
            new() { ["Left"] = [], ["Right"] = [] },
            [Session(8, 18, (8, 9), null), Session(8, 18, (8, 9), null, loadId: "Right")]);

        // Act
        var timeline = Build(results, hiddenLoadIds: ["Left"]);

        // Assert: it can be shown again.
        Assert.Equal(["Left", "Right"], timeline.LoadIds.ToArray());
        Assert.Equal("Right", Assert.Single(timeline.Left.Stretches).LoadId);
        Assert.Equal("Right", Assert.Single(timeline.Sessions).LoadId);
        Assert.Equal(5000m, timeline.Left.Energy.Total);
    }

    private static DayTimeline Build(SimulationComparison results, int index = 1, HashSet<string>? hiddenLoadIds = null) =>
        DayTimelineBuilder.Create(results, index, hiddenLoadIds ?? []);

    private static (StretchKind Kind, double From, double To)[] Describe(TimelineColumn column) =>
        [.. column.Stretches.Select(stretch => (stretch.Kind, (stretch.From - At(0)).TotalHours, (stretch.To - At(0)).TotalHours))];
}
