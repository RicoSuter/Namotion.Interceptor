using HomeBlaze.Energy.Simulation.Recording;
using HomeBlaze.Energy.Simulation.Recording.Sources;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Simulation.Recording;

/// <summary>
/// The result must not depend on how a time range is cut into reads.
/// </summary>
public class TimelineCutTests
{
    private const int StepCount = RandomDays.StepCount;

    private static readonly DateTimeOffset Start = RandomDays.Start;

    private static readonly RecordedSources Sources = RandomDays.Sources;

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task WhenARangeIsReadInPieces_ThenTheStepsAreTheSameAsInOneRead(int seed)
    {
        // Arrange
        var random = new Random(seed);
        var house = RandomDays.Record(random, TimeSpan.FromMinutes(1));
        var whole = await house.ReadAsync(Sources, Start, At(StepCount));
        var negativeEnergy = (Pv: 0m, BaseLoad: 0m);

        // Act & Assert
        for (var from = 0; from < StepCount;)
        {
            var to = Math.Min(StepCount, from + random.Next(1, random.Next(2) == 0 ? 8 : 400));
            var piece = await house.ReadAsync(Sources, At(from), At(to));
            for (var index = 0; index < piece.Count; index++)
            {
                AssertSameStep(whole, from + index, piece, index);
            }

            var pieceEnergy = piece.GetNegativeEnergy();
            negativeEnergy = (negativeEnergy.Pv + pieceEnergy.Pv, negativeEnergy.BaseLoad + pieceEnergy.BaseLoad);
            from = to;
        }

        var wholeEnergy = whole.GetNegativeEnergy();
        Assert.Equal(wholeEnergy.BaseLoad, negativeEnergy.BaseLoad, 12);
        Assert.Equal(wholeEnergy.Pv, negativeEnergy.Pv, 12);
        Assert.True(negativeEnergy.BaseLoad > 0m && negativeEnergy.Pv > 0m);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task WhenReadingContinuesAfterAnOpenSession_ThenAllSessionsAreTheSameAsInOneRead(int seed)
    {
        // Arrange
        var random = new Random(seed);
        var house = RandomDays.Record(random, TimeSpan.FromMinutes(1));
        var whole = await house.ReadAsync(Sources, Start, At(StepCount));
        var sessions = new List<ChargingSession>();

        // Act: the history reaches only to the longest delay after the end of every read.
        var from = Start;
        for (var step = 0; step < StepCount;)
        {
            step = Math.Min(StepCount, step + random.Next(1, 300));
            house.Now = At(step).AddMinutes(2);
            var timeline = await house.ReadAsync(Sources, from, At(step));
            sessions.RemoveAll(session => session.PluggedInAt >= from);
            sessions.AddRange(timeline.Sessions);
            from = timeline.ContinueFrom;
        }

        // Assert
        Assert.Equal(whole.Sessions.ToArray(), sessions);
        Assert.True(whole.Sessions.Length > 10);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task WhenTheHistoryReachesTheLongestDelayAfterTheEnd_ThenLaterValuesChangeNothing(int seed)
    {
        // Arrange
        var random = new Random(seed);
        var house = RandomDays.Record(random, TimeSpan.FromMinutes(1));
        var whole = await house.ReadAsync(Sources, Start, At(StepCount));

        // Act & Assert
        for (var run = 0; run < 100; run++)
        {
            var to = random.Next(20, StepCount);
            house.Now = At(to).AddMinutes(2);
            var timeline = await house.ReadAsync(Sources, At(to - 20), At(to));
            for (var index = 0; index < timeline.Count; index++)
            {
                AssertSameStep(whole, to - 20 + index, timeline, index);
            }
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task WhenAReaderReadsOverlappingRanges_ThenTheyAreTheSameAsFromANewReader(int seed)
    {
        // Arrange
        var random = new Random(seed);
        var house = RandomDays.Record(random, TimeSpan.FromMinutes(1));
        var reader = new TimelineReader(() => [house.Store]);
        var from = 0;

        // Act & Assert: the start often stays where it is, and the end sometimes goes back.
        for (var to = 1; to < StepCount; to = Math.Max(from + 1, to + random.Next(-50, 400)))
        {
            house.Now = At(to).AddMinutes(2);
            var expected = await house.ReadAsync(Sources, At(from), At(to));
            var actual = await reader.ReadAsync(Sources, At(from), At(to), RecordedHouse.Step, CancellationToken.None);

            Assert.Equal(expected.Sessions.ToArray(), actual.Sessions.ToArray());
            Assert.Equal((expected.Count, expected.GetNegativeEnergy()), (actual.Count, actual.GetNegativeEnergy()));
            for (var index = 0; index < expected.Count; index++)
            {
                AssertSameStep(expected, index, actual, index);
            }

            from = random.Next(4) == 0 ? random.Next(from, to) : from;
        }
    }

    [Fact]
    public async Task WhenTheStartStays_ThenOnlyNewStepsAndTheReportingDelayAreQueried()
    {
        // Arrange: the battery reports no power at the start, so the reader looks back for the last one.
        var house = RandomDays.Record(new Random(1), TimeSpan.FromMinutes(1))
            .Record("/Battery/Power", At(90), null)
            .Record("/Battery/Level", At(90), 0.5m);
        var store = new ObservedHistoryStore(house.Store);
        var reader = new TimelineReader(() => [store]);
        var range = (From: At(100), To: At(2000));
        await reader.ReadAsync(Sources, range.From, range.To, RecordedHouse.Step, CancellationToken.None);
        Assert.Contains(store.Queries, query => query.PropertyPath == "/Battery/Power" && query.From < At(90));
        store.Queries.Clear();

        // Act
        await reader.ReadAsync(Sources, range.From, range.To.AddMinutes(1), RecordedHouse.Step, CancellationToken.None);

        // Assert: both values of the battery, grid, production, and both values of each charger.
        Assert.Equal(8, store.Queries.Count);
        Assert.All(store.Queries, query => Assert.Equal((range.To, range.To.AddMinutes(3)), (query.From, query.To)));
    }

    private static void AssertSameStep(HouseTimeline expected, int expectedIndex, HouseTimeline actual, int actualIndex)
    {
        var isCovered = expected.TryGetStep(expectedIndex, out var expectedStep);
        Assert.Equal(isCovered, actual.TryGetStep(actualIndex, out var actualStep));
        Assert.Equal(expectedStep, actualStep);
        for (var charger = 0; isCovered && charger < Sources.Chargers.Length; charger++)
        {
            Assert.Equal(expected.GetChargingPower(charger, expectedIndex), actual.GetChargingPower(charger, actualIndex));
        }
    }

    private static DateTimeOffset At(int step) => Start + step * RecordedHouse.Step;
}
