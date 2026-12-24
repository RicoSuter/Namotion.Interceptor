using System.Collections.Immutable;
using HomeBlaze.Energy.Simulation.Setup;
using HomeBlaze.History.Abstractions;

namespace HomeBlaze.Energy.Tests.Simulation;

public class RecordedTimeTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Step = TimeSpan.FromSeconds(30);

    [Theory]
    [InlineData(0, 0, 0.5)]       // values need a moment to the store
    [InlineData(0, 10, 10)]       // the one that writes in batches decides
    [InlineData(0, 16, 0.5)]      // a store that stopped does not hold back the others
    [InlineData(100, 200, 100)]   // all stopped
    public void WhenStoresRecordUntilDifferentTimes_ThenTheEndIsWhereAllCurrentOnesAreComplete(double first, double second, double expected)
    {
        // Act
        var recorded = new RecordedTime([new FixedStore(-600, -first), new FixedStore(-600, -second)], Now, Step);

        // Assert
        Assert.Equal((false, Now.AddMinutes(-expected)), (recorded.IsEmpty, recorded.End));
    }

    [Theory]
    [InlineData(false, 0, 0.5)]   // one with samples of the time before the recording began has already everything
    [InlineData(true, 0, 10)]     // one that records can still add what is missing
    [InlineData(false, 5, 5)]     // the others are waited for as without it
    public void WhenAStoreEndsWhereAnotherOneBegins_ThenItIsWaitedForOnlyWhenItRecords(bool isRecording, double second, double expected)
    {
        // Act
        var recorded = new RecordedTime(
            [new FixedStore(-600, -10) { IsRecording = isRecording }, new FixedStore(-9.99, -second)], Now, Step);

        // Assert
        Assert.Equal(Now.AddMinutes(-expected), recorded.End);
    }

    [Fact]
    public void WhenNoStoreRecords_ThenTheEndIsTheirLastTime()
    {
        // Act
        var recorded = new RecordedTime(
            [new FixedStore(-600, -10) { IsRecording = false }, new FixedStore(-10, -5) { IsRecording = false }], Now, Step);

        // Assert
        Assert.Equal(Now.AddMinutes(-5), recorded.End);
    }

    [Fact]
    public void WhenStoresOverlap_ThenTheirCommonTimeCountsOnce()
    {
        // Act
        var recorded = new RecordedTime([new FixedStore(-60, -20), new FixedStore(-30, 0), new FixedStore(-90, -80)], Now, Step);

        // Assert
        Assert.Equal(TimeSpan.FromMinutes(65), recorded.GetCoveredTime(Now.AddMinutes(-85), Now));
        Assert.Equal(TimeSpan.Zero, recorded.GetCoveredTime(Now, Now));
    }

    [Fact]
    public void WhenTwoStoresMeetWithinAStep_ThenThisStepIsNotRecorded()
    {
        // Act
        var recorded = new RecordedTime([new FixedStore(-60, -20.25), new FixedStore(-20.25, 0)], Now, Step);

        // Assert
        Assert.Equal(TimeSpan.FromMinutes(59.5), recorded.GetCoveredTime(Now.AddMinutes(-60), Now));
    }

    [Fact]
    public void WhenAStoreHasNoAverages_ThenItsTimeIsNotRecorded()
    {
        // Act
        var recorded = new RecordedTime(
            [new FixedStore(-60, 0) { SupportedAggregations = new HashSet<string>() }, new FixedStore(-20, 0)], Now, Step);

        // Assert
        Assert.Equal(TimeSpan.FromMinutes(20), recorded.GetCoveredTime(Now.AddMinutes(-60), Now));
    }

    [Fact]
    public void WhenNoStoreHasValues_ThenItIsEmpty() => Assert.True(new RecordedTime([], Now, Step).IsEmpty);

    private sealed class FixedStore(double fromMinutes, double toMinutes) : IHistoryStore
    {
        public bool IsRecording { get; init; } = true;

        public int Priority => 0;

        public ImmutableArray<HistoryCoverage> CoverageRanges => [new(Now.AddMinutes(fromMinutes), Now.AddMinutes(toMinutes))];

        public IReadOnlySet<string> SupportedAggregations { get; init; } = new HashSet<string> { HistoryAggregations.TimeWeightedAverage };

        public Task<HistorySeries> QueryAsync(HistoryQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<HistoryPoint?> GetSampleAtOrBeforeAsync(string propertyPath, DateTimeOffset asOf, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<HistoryPoint?> GetLastNumericSampleBeforeAsync(string propertyPath, DateTimeOffset before, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
