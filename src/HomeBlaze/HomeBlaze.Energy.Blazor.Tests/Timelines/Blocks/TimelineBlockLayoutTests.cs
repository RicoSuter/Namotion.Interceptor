using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Blazor.Timelines;
using HomeBlaze.Energy.Blazor.Timelines.Blocks;
using HomeBlaze.Energy.Blazor.Timelines.Stretches;
using HomeBlaze.Energy.Results.Profiles;
using static HomeBlaze.Energy.Blazor.Tests.Testing.TimelineDay;

namespace HomeBlaze.Energy.Blazor.Tests.Timelines.Blocks;

public class TimelineBlockLayoutTests
{
    private const double Minute = 1d / 60d;

    [Fact]
    public void WhenACarCharges_ThenItsBlockStandsAtItsTime()
    {
        // Act
        var block = Assert.Single(Layout(Charging(10, 12, 4100m, reason: LoadReasonKind.OnSurplus)));

        // Assert: the axis begins at 08:00.
        Assert.Equal((2d * TimelineAxis.HourHeight, 2d * TimelineAxis.HourHeight), (block.Top, block.Height));
    }

    [Theory]
    [InlineData(35)]
    [InlineData(45)]
    public void WhenACarChargesOnlyFor5Minutes_ThenItsBlockIsLargeEnoughAndTheWaitAfterItStaysVisible(int wait)
    {
        // Act
        var end = 10 + (5 + wait) * Minute;
        var blocks = Layout(
            Charging(10, 10 + 5 * Minute, 4100m, reason: LoadReasonKind.OnSurplus),
            Idle(10 + 5 * Minute, end, LoadReasonKind.WaitingForSurplus),
            Charging(end, end + 5 * Minute, 4100m, reason: LoadReasonKind.OnSurplus));

        // Assert
        Assert.Equal([(StretchKind.Charging, true), (StretchKind.Waiting, false), (StretchKind.Charging, true)], blocks.Select(block => (block.Stretch.Kind, block.HasRoomForText)));
        Assert.Equal((TimelineBlockLayout.TextHeight, TimelineBlockLayout.TextHeight), (blocks[0].Height, blocks[2].Height));
        AssertStartsAreKept(blocks);
        AssertWithoutOverlap(blocks);
    }

    [Fact]
    public void WhenTheSunComesAndGoesAllDay_ThenEveryChargingKeepsItsStartWithoutAnOverlap()
    {
        // Arrange: 60 times 5 min of charging and 5 to 45 min of waiting.
        var random = new Random(3);
        var periods = new List<LoadPeriod>();
        for (var hour = 0.5; hour < 23;)
        {
            var pause = random.Next(5, 45) * Minute;
            periods.Add(Charging(hour, hour + 5 * Minute, 4100m, reason: LoadReasonKind.OnSurplus));
            periods.Add(Idle(hour + 5 * Minute, hour + 5 * Minute + pause, LoadReasonKind.WaitingForSurplus));
            hour += 5 * Minute + pause;
        }

        // Act
        var blocks = Layout([.. periods]);

        // Assert
        AssertStartsAreKept(blocks);
        AssertWithoutOverlap(blocks);
    }

    [Fact]
    public void WhenAnotherChargingFollowsShortlyAfterAGap_ThenBothKeepTheirStart()
    {
        // Act: nothing was recorded for 10 min.
        var blocks = Layout(
            Charging(10, 10 + 5 * Minute, 4100m, reason: LoadReasonKind.OnSurplus), Charging(10 + 15 * Minute, 12, 4100m, reason: LoadReasonKind.OnSurplus));

        // Assert
        Assert.Equal([false, true], blocks.Select(block => block.HasRoomForText));
        AssertStartsAreKept(blocks);
        AssertWithoutOverlap(blocks);
    }

    [Fact]
    public void WhenAShortChargingIsJustBeforeMidnight_ThenItsBlockKeepsItsStartAndReachesBelowTheAxis()
    {
        // Act
        var blocks = Layout(Idle(20, 24 - 5 * Minute, LoadReasonKind.WaitingForSurplus), Charging(24 - 5 * Minute, 24, 11000m, reason: LoadReasonKind.KeptAtMinimum));

        // Assert
        Assert.Equal((6d - 5d * Minute) * TimelineAxis.HourHeight, blocks[^1].Top, 6);
        Assert.Equal(TimelineBlockLayout.TextHeight, blocks[^1].Height);
        AssertWithoutOverlap(blocks);
    }

    private static TimelineBlock[] Layout(params LoadPeriod[] periods)
    {
        var results = Create([], periods, [Session((periods[0].From - At(0)).TotalHours, null, null, (10, 24), missingEnergy: 5000m)]);
        var timeline = DayTimelineBuilder.Create(results, 1, []);
        return [.. TimelineBlockLayout.Create(timeline.Right.Stretches, TimelineAxis.Create(timeline, Date, TimeZoneInfo.Utc))];
    }

    // The axis begins at a whole hour before the first change.
    private static void AssertStartsAreKept(TimelineBlock[] blocks) => Assert.All(
        blocks.Where(block => block.Stretch.Kind == StretchKind.Charging),
        block => Assert.Equal((block.Stretch.From - blocks[0].Stretch.From).TotalHours * TimelineAxis.HourHeight, block.Top - blocks[0].Top, 6));

    private static void AssertWithoutOverlap(TimelineBlock[] blocks) =>
        Assert.All(blocks.Zip(blocks.Skip(1)), pair => Assert.True(pair.First.Top + pair.First.Height <= pair.Second.Top + 0.001, $"{pair.First.Stretch.From} overlaps"));
}
