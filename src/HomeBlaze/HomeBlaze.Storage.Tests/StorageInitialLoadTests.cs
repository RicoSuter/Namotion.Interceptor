using FluentStorage.Storage;
using HomeBlaze.Storage.Abstractions;

namespace HomeBlaze.Storage.Tests;

public class StorageInitialLoadTests : StorageTestBase
{
    [Fact]
    public async Task WhenTheStorageConnects_ThenInitialLoadCompletesAfterTheFirstPassWithTheSubjectsPlaced()
    {
        // Arrange
        WriteFile("Notes.txt");
        var storage = CreateStorage();
        var isCompletedBeforeConnecting = storage.InitialLoad.IsCompleted;

        // Act
        var connect = storage.ConnectAsync(CancellationToken.None);
        await storage.InitialLoad.WaitAsync(DeadlockTimeout);

        // Assert
        Assert.False(isCompletedBeforeConnecting);
        Assert.Equal(StorageStatus.Connected, storage.Status);
        Assert.Contains("Notes.txt", storage.Children.Keys);
        await connect;
    }

    [Theory]
    [InlineData("")]
    [InlineData("File.txt/Root")]
    public async Task WhenTheConnectFails_ThenInitialLoadCompletes(string relativeConnectionString)
    {
        // Arrange
        WriteFile("File.txt");
        var storage = CreateStorage(configure: storage => storage.ConnectionString =
            relativeConnectionString.Length == 0 ? string.Empty : GetFullPath(relativeConnectionString));

        // Act
        await Assert.ThrowsAnyAsync<Exception>(() => storage.ConnectAsync(CancellationToken.None));
        await storage.InitialLoad.WaitAsync(DeadlockTimeout);

        // Assert
        Assert.Equal(StorageStatus.Error, storage.Status);
    }

    [Fact]
    public async Task WhenTheStorageIsDisposedBeforeConnecting_ThenInitialLoadCompletes()
    {
        // Arrange
        var storage = CreateStorage();

        // Act
        storage.Dispose();

        // Assert
        await storage.InitialLoad.WaitAsync(DeadlockTimeout);
    }

    [Fact]
    public async Task WhenTheStorageIsStoppedBeforeConnecting_ThenInitialLoadCompletes()
    {
        // Arrange
        var storage = CreateStorage();

        // Act
        await storage.StopAsync(CancellationToken.None);

        // Assert
        await storage.InitialLoad.WaitAsync(DeadlockTimeout);
    }

    [Fact]
    public async Task WhenTheStartIsCanceledBeforeConnecting_ThenInitialLoadCompletesWithTheStop()
    {
        // Arrange
        var storage = CreateStorage();

        // Act
        await storage.StartAsync(new CancellationToken(canceled: true));
        await storage.StopAsync(CancellationToken.None);

        // Assert
        await storage.InitialLoad.WaitAsync(DeadlockTimeout);
        Assert.Equal(StorageStatus.Disconnected, storage.Status);
    }

    [Fact]
    public async Task WhenTheStorageIsStoppedDuringTheFirstPass_ThenInitialLoadCompletesOnlyAfterIt()
    {
        // Arrange
        PausableStore? client = null;
        Task? listingReached = null;
        var storage = CreateStorage(configure: container => container.ClientDecorator = inner =>
        {
            client = new PausableStore(inner);
            listingReached = client.PauseNext(nameof(IStore.ListObjects));
            return client;
        });
        var connect = storage.ConnectAsync(CancellationToken.None);
        await listingReached!;

        // Act
        await storage.StopAsync(CancellationToken.None);
        var isCompletedDuringFirstPass = storage.InitialLoad.IsCompleted;
        client!.Release();
        await storage.InitialLoad.WaitAsync(DeadlockTimeout);

        // Assert
        Assert.False(isCompletedDuringFirstPass);
        Assert.Equal(StorageStatus.Connected, storage.Status);
        await connect;
    }

    [Fact]
    public async Task WhenTheStorageReconnects_ThenInitialLoadStaysCompleted()
    {
        // Arrange
        var storage = await ConnectAsync();
        var initialLoad = storage.InitialLoad;

        // Act
        await storage.ConnectAsync(CancellationToken.None);

        // Assert
        Assert.Same(initialLoad, storage.InitialLoad);
        Assert.True(storage.InitialLoad.IsCompletedSuccessfully);
    }
}
