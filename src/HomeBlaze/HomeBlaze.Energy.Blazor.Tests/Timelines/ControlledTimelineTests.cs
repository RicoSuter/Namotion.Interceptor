using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Blazor.Timelines;
using HomeBlaze.Energy.Blazor.Timelines.Stretches;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Results.Profiles;
using static HomeBlaze.Energy.Blazor.Tests.Testing.TimelineDay;

namespace HomeBlaze.Energy.Blazor.Tests.Timelines;

/// <summary>Days on which the energy manager really controlled the car, so that what really happened is on the other side.</summary>
public class ControlledTimelineTests
{
    private static readonly LoadPeriod[] AtOnce = [Charging(8, 10, 11000m), Idle(10, 18)];
    private static readonly LoadPeriod[] WithSun =
        [Idle(8, 11, LoadReasonKind.WaitingForSurplus), Charging(11, 16, 4400m, reason: LoadReasonKind.OnSurplus), Idle(16, 18, LoadReasonKind.OnSurplus)];

    private static readonly LoadPeriod[] Simulated = [Charging(9, 14, 4400m, reason: LoadReasonKind.OnSurplus), Idle(14, 18, LoadReasonKind.OnSurplus)];

    [Fact]
    public void WhenTheManagerControlledTheWholeDay_ThenTheRealSideIsTheRightOne()
    {
        // Arrange
        var results = CreateControlled([(0, 24)], WithSun, AtOnce, Simulated, [Session(8, 18, (11, 16), (9, 14)) with { ActiveShare = 1m, WithoutManager = Session(8, 18, (8, 10), null).Real }]);

        // Act
        var timeline = Build(results);

        // Assert
        Assert.Equal(("Without the energy manager", "simulated"), (timeline.Left.Title, Label(timeline.Left)));
        Assert.Equal(("With the energy manager", "real"), (timeline.Right.Title, Label(timeline.Right)));
        Assert.Equal([(StretchKind.Charging, 8d, 10d), (StretchKind.Full, 10d, 18d)], Describe(timeline.Left));
        Assert.Equal([(StretchKind.Waiting, 8d, 11d), (StretchKind.Charging, 11d, 16d), (StretchKind.Full, 16d, 18d)], Describe(timeline.Right));
        Assert.All(timeline.Left.Stretches, stretch => Assert.False(stretch.Source.IsReal));
        Assert.All(timeline.Right.Stretches, stretch => Assert.True(stretch.Source.IsReal));
        Assert.Equal("Waited", TimelineText.Describe(timeline.Right.Stretches[0]));
        Assert.Equal("Would have charged with 11 kW", TimelineText.Describe(timeline.Left.Stretches[0]));
    }

    [Fact]
    public void WhenTheManagerIsSwitchedOnDuringTheDay_ThenBothSidesAreRealInTheirTime()
    {
        // Arrange: really at once until 12:00, then the manager has the car.
        LoadPeriod[] real = [Charging(8, 12, 2000m), Charging(12, 15, 4400m, reason: LoadReasonKind.OnSurplus), Idle(15, 18, LoadReasonKind.OnSurplus)];
        LoadPeriod[] withoutManager = [Charging(8, 12, 2000m), Charging(12, 13, 11000m), Idle(13, 18)];
        LoadPeriod[] managed = [Idle(8, 12, LoadReasonKind.WaitingForSurplus), Charging(12, 15, 4400m, reason: LoadReasonKind.OnSurplus), Idle(15, 18)];
        var results = CreateControlled([(12, 38)], real, withoutManager, managed, [Session(8, 18, (8, 15), (12, 15)) with { ActiveShare = 0.6m }]);

        // Act
        var timeline = Build(results);

        // Assert
        Assert.Equal(("real until 12:00, then simulated", "simulated until 12:00, then real"), (Label(timeline.Left), Label(timeline.Right)));
        Assert.Equal([(8d, true), (12d, false)], Sources(timeline.Left)[..2]);
        Assert.Equal([(8d, false), (12d, true)], Sources(timeline.Right)[..2]);
        Assert.Equal(11000m, timeline.Left.Stretches[1].MaximumPower);
        Assert.Equal(
            "The energy manager was switched on at 12:00. From then on the day with it is real and the day without it is simulated.",
            CreateText().DescribeSwitch(Assert.Single(timeline.Right.Switches)));
    }

    [Theory]
    [InlineData(LoadReasonKind.WaitingForSurplus, StretchKind.Waiting)]
    [InlineData(LoadReasonKind.StartingSoon, StretchKind.Waiting)]
    [InlineData(LoadReasonKind.SwitchedOff, StretchKind.Waiting)]
    [InlineData(LoadReasonKind.OnSurplus, StretchKind.Full)]
    [InlineData(LoadReasonKind.DrawsLess, StretchKind.Full)]
    [InlineData(null, StretchKind.Waiting)]
    public void WhenTheCarStoppedToCharge_ThenItIsOnlyFullWhenTheManagerOfferedItPower(LoadReasonKind? reason, StretchKind expected)
    {
        // Arrange
        LoadPeriod[] real = [Charging(8, 12, 4400m, reason: LoadReasonKind.OnSurplus), Idle(12, 18, reason)];
        var results = CreateControlled([(0, 24)], real, AtOnce, real, [Session(8, 18, (8, 12), (8, 12)) with { ActiveShare = 1m }]);

        // Act & Assert
        Assert.Equal(expected, Build(results).Right.Stretches[^1].Kind);
    }

    [Fact]
    public void WhenTheCarChargedByItselfWhileTheManagerWasOn_ThenItWasProbablyFullAfterThat()
    {
        // Arrange: the wallbox is set to charge at once, so the manager has no reason for it.
        var results = CreateControlled([(0, 24)], AtOnce, AtOnce, AtOnce, [Session(8, 18, (8, 10), (8, 10)) with { ActiveShare = 1m }]);

        // Act & Assert
        Assert.Equal(StretchKind.Full, Build(results).Right.Stretches[^1].Kind);
    }

    [Theory]
    [InlineData(LoadReasonKind.OnSurplus, "It could have charged, but the car took no power.")]
    [InlineData(LoadReasonKind.DrawsLess, "It could have charged, but the car took no power.")]
    [InlineData(LoadReasonKind.WaitingForSurplus, "There was not enough spare solar power for long enough.")]
    public void WhenARealCarDidNotCharge_ThenItHasNoReasonForCharging(LoadReasonKind reason, string expected)
    {
        // Arrange: it pauses and goes on, so it is not full.
        LoadPeriod[] real = [Charging(8, 10, 4400m, reason: LoadReasonKind.OnSurplus), Idle(10, 13, reason), Charging(13, 14, 4400m, reason: LoadReasonKind.OnSurplus)];
        var results = CreateControlled([(0, 24)], real, AtOnce, real, [Session(8, 18, (8, 14), (8, 14)) with { ActiveShare = 1m }]);

        // Act & Assert
        Assert.Equal(expected, CreateText().DescribeReason(Build(results).Right.Stretches[1]));
    }

    [Fact]
    public void WhenAWaitingCarWasMostlyWithoutAReason_ThenTheOneThatIsKnownIsTold()
    {
        // Arrange: the values of the meter were missing for the longest part.
        LoadPeriod[] real = [Charging(8, 9, 4400m, reason: LoadReasonKind.OnSurplus), Idle(9, 10, LoadReasonKind.WaitingForSurplus), Idle(10, 14), Charging(14, 15, 4400m)];
        var results = CreateControlled([(0, 24)], real, AtOnce, real, [Session(8, 18, (8, 15), (8, 15)) with { ActiveShare = 1m }]);

        // Act & Assert
        Assert.Equal(
            "The longest of several reasons: There was not enough spare solar power for long enough.", CreateText().DescribeReason(Build(results).Right.Stretches[1]));
    }

    [Fact]
    public void WhenHomeBlazeIsRestarted_ThenThisIsNoSwitch()
    {
        // Arrange: 5 minutes without control, and later an hour without any values.
        var results = CreateControlled([(0, 9), (9 + 5 / 60d, 12), (13, 24 + 14)], WithSun, AtOnce, Simulated, [Session(8, 18, (11, 16), (9, 14)) with { ActiveShare = 0.95m }]);
        var day = results.DayProfiles[1];
        results = results with
        {
            DayProfiles = results.DayProfiles.SetItem(1, day with { PvPower = [.. day.PvPower.Select((power, index) => index / 12 == 12 ? float.NaN : power)] })
        };

        // Act
        var timeline = Build(results);

        // Assert
        Assert.Empty(timeline.Right.Switches);
        Assert.True(timeline.Right.IsReal);
    }

    [Fact]
    public void WhenTheManagerIsSwitchedOnAndOff_ThenTheSidesArePartlyReal()
    {
        // Arrange
        var results = CreateControlled([(9, 10), (12, 13)], AtOnce, AtOnce, Simulated, []);

        // Act
        var timeline = Build(results);

        // Assert
        Assert.Equal(4, timeline.Left.Switches.Length);
        Assert.Equal(("partly real", "partly real"), (Label(timeline.Left), Label(timeline.Right)));
    }

    [Theory]
    [InlineData(true, "Saved 1.00 on this day")]
    [InlineData(false, "Would have saved 1.00 on this day")]
    public void WhenBothSidesHaveTheSameEnergy_ThenTheSavingIsOnlyRealWhenTheRightSideIs(bool isControlled, string expected)
    {
        // Arrange: 22 kWh at once from the grid, or from the sun.
        LoadPeriod[] expensive = [Charging(8, 10, 11000m, energy: new(0m, 0m, 10667m))];
        LoadPeriod[] cheap = [Charging(11, 16, 4400m, reason: LoadReasonKind.OnSurplus, energy: new(0m, 0m, 10667m))];
        cheap = [cheap[0] with { GridCost = expensive[0].GridCost - 1m }];
        var results = isControlled
            ? CreateControlled([(0, 24)], cheap, expensive, cheap, [])
            : Create(expensive, cheap, []);

        // Act & Assert
        Assert.Equal(expected, CreateText().DescribeSaving(Build(results))?.Replace("CHF ", string.Empty, StringComparison.Ordinal));
    }

    private static DayTimeline Build(SimulationComparison results) => DayTimelineBuilder.Create(results, 1, []);

    private static string Label(TimelineColumn column) => CreateText().DescribeLabel(column);

    private static TimelineText CreateText()
    {
        var timeZone = new TimeZoneDisplayService();
        timeZone.SetResolved(TimeZonePreference.Automatic, TimeZoneInfo.Utc);
        return new TimelineText(timeZone, new Dictionary<string, string> { ["Left"] = "Charger left" }, "CHF", hasBattery: true, averageImportPrice: 0.3m);
    }

    private static (StretchKind Kind, double From, double To)[] Describe(TimelineColumn column) =>
        [.. column.Stretches.Select(stretch => (stretch.Kind, (stretch.From - At(0)).TotalHours, (stretch.To - At(0)).TotalHours))];

    private static (double From, bool IsReal)[] Sources(TimelineColumn column) =>
        [.. column.Stretches.Select(stretch => ((stretch.From - At(0)).TotalHours, stretch.Source.IsReal))];
}
