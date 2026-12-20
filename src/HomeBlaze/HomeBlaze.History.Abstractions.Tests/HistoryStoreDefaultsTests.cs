using System.Collections.Immutable;

namespace HomeBlaze.History.Abstractions.Tests;

public class HistoryStoreDefaultsTests
{
    [Fact]
    public async Task WhenAPersistentStoreIsNotRunning_ThenTheLastNumberIsNotGuessed()
    {
        // Arrange
        IHistoryStore store = new EmptyStore(isPersistent: true, isRunning: false);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await store.GetLastRecordedNumberAsync("/a/Value", CancellationToken.None));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task WhenAStoreRunsOrIsNotPersistent_ThenItAnswersThatNothingIsRecorded(bool isPersistent, bool isRunning)
    {
        // Arrange
        IHistoryStore store = new EmptyStore(isPersistent, isRunning);

        // Act
        var sample = await store.GetLastRecordedNumberAsync("/a/Value", CancellationToken.None);

        // Assert
        Assert.Null(sample);
    }

    private sealed class EmptyStore(bool isPersistent, bool isRunning) : IHistoryStore
    {
        public int Priority => 0;

        public bool IsPersistent => isPersistent;

        public ImmutableArray<HistoryCoverage> CoverageRanges =>
            isRunning ? [new HistoryCoverage(DateTimeOffset.UnixEpoch, DateTimeOffset.MaxValue)] : [];

        public IReadOnlySet<string> SupportedAggregations => new HashSet<string>();

        public Task<HistorySeries> QueryAsync(HistoryQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<HistoryPoint?> GetSampleAtOrBeforeAsync(string propertyPath, DateTimeOffset asOf, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ValueTask<HistoryPoint?> GetLastNumericSampleBeforeAsync(string propertyPath, DateTimeOffset before, CancellationToken cancellationToken) =>
            ValueTask.FromResult<HistoryPoint?>(null);
    }
}
