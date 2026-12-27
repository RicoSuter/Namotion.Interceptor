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
