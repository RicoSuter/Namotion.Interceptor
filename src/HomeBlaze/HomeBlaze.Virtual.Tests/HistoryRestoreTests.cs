using HomeBlaze.Storage.Abstractions;
using HomeBlaze.Virtual.Runtime;
using HomeBlaze.Virtual.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Virtual.Tests;

public class HistoryRestoreTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 5, 0, TimeSpan.Zero);

    private static ValueTask<HistoryRestoreResult> TryRestoreAsync(params IInterceptorSubject[] subjects)
    {
        var graph = new VirtualTestGraph();
        for (var index = 0; index < subjects.Length; index++)
        {
            graph.Add("Subject" + index, subjects[index]);
        }

        return HistoryRestore.TryGetLastNumberAsync(graph.Context.GetService<ISubjectRegistry>(), "/Solar/Energy", CancellationToken.None);
    }

    [Theory]
    [InlineData(StorageStatus.Disconnected)]
    [InlineData(StorageStatus.Initializing)]
    [InlineData(StorageStatus.Error)]
    public async Task WhenAStorageHasNotLoaded_ThenItIsNotReady(StorageStatus status)
    {
        // Act: the store that records already knows nothing, and the storage can still load one that does.
        var result = await TryRestoreAsync(TestHistoryStore.CreateRecording(), new TestStorage { Status = status });

        // Assert
        Assert.False(result.IsReady);
        Assert.Equal("a storage that has not loaded", result.WaitingFor);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenNoStoreKeepsItsData_ThenItIsNotReady(bool hasStoreInMemory)
    {
        // Act: the store in memory alone knows nothing after a restart, also when the file of another one is broken.
        var storage = new TestStorage { Status = StorageStatus.Connected };
        var result = hasStoreInMemory
            ? await TryRestoreAsync(storage, TestHistoryStore.CreateRecording(isPersistent: false))
            : await TryRestoreAsync(storage);

        // Assert
        Assert.False(result.IsReady);
        Assert.Equal("a history store that keeps its data after a restart", result.WaitingFor);
    }

    [Fact]
    public async Task WhenOneOfTwoStoresIsNotRecording_ThenItIsNotReady()
    {
        // Act
        var result = await TryRestoreAsync(TestHistoryStore.CreateRecording(10), new TestHistoryStore());

        // Assert
        Assert.False(result.IsReady);
        Assert.Null(result.Value);
        Assert.Equal("a history store that is not recording", result.WaitingFor);
    }

    [Fact]
    public async Task WhenAStoreStartsDuringTheLookup_ThenItIsNotReady()
    {
        // Arrange: it answered before it could know the sum.
        var store = new TestHistoryStore();
        store.AfterLookup = store.StartRecording;

        // Act
        var result = await TryRestoreAsync(store);

        // Assert
        Assert.False(result.IsReady);
    }

    [Fact]
    public async Task WhenAStoreIsNotRecording_ThenNoStoreIsAsked()
    {
        // Arrange: a lookup makes a store save what is pending, which must not repeat while another one is disabled.
        var recording = TestHistoryStore.CreateRecording(10);

        // Act
        await TryRestoreAsync(recording, new TestHistoryStore());

        // Assert
        Assert.Equal(0, recording.LookupCount);
    }

    [Fact]
    public async Task WhenAStoreStopsDuringTheLookup_ThenItIsNotReady()
    {
        // Arrange
        var store = TestHistoryStore.CreateRecording();
        store.AfterLookup = () => store.CoverageRanges = [];

        // Act
        var result = await TryRestoreAsync(store);

        // Assert
        Assert.False(result.IsReady);
    }

    [Fact]
    public async Task WhenNothingIsRecorded_ThenItIsReadyWithoutAValue()
    {
        // Act
        var result = await TryRestoreAsync(TestHistoryStore.CreateRecording(), new TestStorage { Status = StorageStatus.Connected });

        // Assert
        Assert.True(result.IsReady);
        Assert.Null(result.Value);
        Assert.Null(result.WaitingFor);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTwoStoresHaveAValue_ThenTheNewestCounts(bool isNewestFirst)
    {
        // Arrange
        var older = TestHistoryStore.CreateRecording(10, Now.AddMinutes(-5));
        var newer = TestHistoryStore.CreateRecording(20, Now.AddMinutes(-4));

        // Act
        var result = isNewestFirst ? await TryRestoreAsync(newer, older) : await TryRestoreAsync(older, newer);

        // Assert
        Assert.True(result.IsReady);
        Assert.Equal(20, result.Value);
        Assert.Equal("/Solar/Energy", newer.RequestedPath);
    }
}
