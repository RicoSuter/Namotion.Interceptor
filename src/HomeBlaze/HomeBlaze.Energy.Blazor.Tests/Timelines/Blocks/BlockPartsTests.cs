using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Blazor.Timelines;
using HomeBlaze.Energy.Blazor.Timelines.Blocks;
using HomeBlaze.Energy.Blazor.Timelines.Stretches;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Results.Profiles;
using static HomeBlaze.Energy.Blazor.Tests.Testing.TimelineDay;

namespace HomeBlaze.Energy.Blazor.Tests.Timelines.Blocks;

public class BlockPartsTests
{
    private const double Minute = 1d / 60d;

    [Fact]
    public void WhenADayIsUnsteady_ThenTheBlocksNameEveryPauseAlsoToAFinger()
    {
        for (var seed = 1; seed <= 300; seed++)
        {
            // Arrange: some cars, each with a change every 1 to 50 min.
            var random = new Random(seed);
            var (periods, sessions) = CreateDay(random);
            var results = Create([], [.. periods], [.. sessions]);

            // Act
            var timeline = DayTimelineBuilder.Create(results, 1, []);
            TimelineBlock[] blocks = [.. TimelineBlockLayout.Create(timeline.Right.Stretches, TimelineAxis.Create(timeline, Date, TimeZoneInfo.Utc))];
            var large = blocks.Where(block => block.HasRoomForText).ToArray();
            var named = GetNamed(blocks, blocks, timeline.Right.Parts);

            // Assert
            var pauses = GetPauses(periods, sessions).ToArray();
            Assert.All(pauses, pause => Assert.Contains(pause, named));
            if (large.Length > 0)
            {
                Assert.Equal(named, GetNamed(blocks, large, timeline.Right.Parts));
            }
        }
    }

    [Fact]
    public void WhenAnotherLargeBlockFollows_ThenItsPartsAreItsOwn()
    {
        // Arrange
        var results = Create(
            [],
            [Idle(8, 10, LoadReasonKind.WaitingForSurplus), Charging(10, 12, 5000m, reason: LoadReasonKind.OnSurplus), Idle(12, 14, LoadReasonKind.WaitingForSurplus)],
            [Session(8, 14, null, (10, 12), missingEnergy: 5000m)]);
        var timeline = DayTimelineBuilder.Create(results, 1, []);
        TimelineBlock[] blocks = [.. TimelineBlockLayout.Create(timeline.Right.Stretches, TimelineAxis.Create(timeline, Date, TimeZoneInfo.Utc))];

        // Act
        var parts = blocks.Select(block => BlockParts.Get(blocks, block.Stretch, timeline.Right.Parts).Count);

        // Assert
        Assert.Equal([1, 1, 1], parts);
    }

    private static (DateTimeOffset From, DateTimeOffset To)[] GetNamed(TimelineBlock[] blocks, TimelineBlock[] selected, IReadOnlyList<TimelineStretch> parts) => [.. selected
        .SelectMany(block => BlockParts.Get(blocks, block.Stretch, parts))
        .Where(part => part.Kind != StretchKind.Charging)
        .Select(part => (part.From, part.To))
        .Distinct()
        .Order()];

    // What the car did itself, independent of how it is combined: every time without charging that is not only a moment.
    private static IEnumerable<(DateTimeOffset From, DateTimeOffset To)> GetPauses(List<LoadPeriod> periods, List<SessionResult> sessions) => sessions
        .SelectMany(session => Combine(periods.Where(period => period.From >= session.PluggedInAt && period.To <= session.UnpluggedAt)))
        .Where(pause => pause.To - pause.From >= TimeSpan.FromMinutes(3));

    private static IEnumerable<(DateTimeOffset From, DateTimeOffset To)> Combine(IEnumerable<LoadPeriod> periods)
    {
        DateTimeOffset? start = null;
        var end = default(DateTimeOffset);
        foreach (var period in periods)
        {
            if (period.IsCharging && start is { } from)
            {
                yield return (from, end);
                start = null;
            }
            else if (!period.IsCharging)
            {
                start ??= period.From;
                end = period.To;
            }
        }

        if (start is { } last)
        {
            yield return (last, end);
        }
    }

    private static (List<LoadPeriod> Periods, List<SessionResult> Sessions) CreateDay(Random random)
    {
        LoadReasonKind[] reasons = [LoadReasonKind.OnSurplus, LoadReasonKind.OnBattery, LoadReasonKind.KeptAtMinimum];
        var (periods, sessions) = (new List<LoadPeriod>(), new List<SessionResult>());
        for (var hour = random.Next(0, 600) * Minute; hour < 23;)
        {
            var start = hour;
            (double From, double To)? charged = null;
            for (var count = random.Next(1, 15); count > 0 && hour < 23; count--)
            {
                var end = hour + random.Next(1, 50) * Minute;
                if (random.Next(2) == 0)
                {
                    periods.Add(Idle(hour, end, LoadReasonKind.WaitingForSurplus));
                }
                else
                {
                    periods.Add(Charging(hour, end, random.Next(4000, 11000), reason: reasons[random.Next(reasons.Length)]));
                    charged = (charged?.From ?? hour, end);
                }

                hour = end;
            }

            // It left with less, so it is never full.
            sessions.Add(Session(start, hour, null, charged, missingEnergy: 5000m));
            hour += random.Next(1, 300) * Minute;
        }

        return (periods, sessions);
    }
}
