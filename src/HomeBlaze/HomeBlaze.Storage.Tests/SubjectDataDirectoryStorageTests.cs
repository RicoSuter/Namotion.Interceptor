using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Storage.Tests;

/// <summary>
/// The data folders of subjects in storages that the application loads: a real root manager loads a root storage on
/// <see cref="StorageTestBase.StorageDirectory"/>, and the hosted service handler of the context starts and stops the
/// subjects, so the lifecycle handlers run in the order of the application.
/// </summary>
public class SubjectDataDirectoryStorageTests : StorageTestBase
{
    private readonly DirectoryInfo _dataDirectory;
    private RootManager? _rootManager;
    private IHostedService? _host;

    public SubjectDataDirectoryStorageTests()
    {
        DataOwnerDevice.Reset();
        _dataDirectory = CreateTemporaryDirectory();
    }

    public override async Task DisposeAsync()
    {
        try
        {
            // In the order of the host.
            if (_host is not null)
            {
                await _host.StopAsync(CancellationToken.None);
            }

            if (_rootManager is not null)
            {
                await _rootManager.StopAsync(CancellationToken.None);
                await _rootManager.StoppedAsync(CancellationToken.None);
            }

            if (_rootManager?.Root is FluentStorageContainer root)
            {
                await StorageCleanup.DisposeAsync([root, .. root.Children.Values.OfType<FluentStorageContainer>()]);
            }
        }
        finally
        {
            await base.DisposeAsync();
        }
    }

    [Fact]
    public async Task WhenAnOwnerFileIsLoaded_ThenItsIdIsSavedInTheFile()
    {
        // Arrange
        WriteFile("Owner.json", DataOwnerDevice.Serialize("owner"));
        var storage = await StartApplicationAsync();
        var owner = Assert.IsType<DataOwnerDevice>(storage.Children["Owner"]);

        // Act
        var directory = await owner.WhenStartedAsync();
        await storage.ReconcileAsync();

        // Assert
        var id = owner.DataDirectoryId;
        Assert.NotNull(id);
        Assert.Contains($"\"dataDirectoryId\": \"{id}\"", await File.ReadAllTextAsync(GetFullPath("Owner.json")));
        Assert.Same(owner, storage.Children["Owner"]);
        Assert.Single(DataOwnerDevice.Created);
        Assert.Equal(GetSubjectFolder(id), directory);
        Assert.True(Directory.Exists(directory));
    }

    [Fact]
    public async Task WhenAnOwnerFileIsDeletedWithTheDeleteOperation_ThenItsFolderAndItsNestedOwnersFoldersAreDeleted()
    {
        // Arrange
        WriteFile("Owner.json", DataOwnerDevice.Serialize("owner", childName: "child"));
        var storage = await StartApplicationAsync();
        var owner = Assert.IsType<DataOwnerDevice>(storage.Children["Owner"]);
        var child = owner.Child!;
        var ownerDirectory = await owner.WhenStartedAsync();
        var childDirectory = await child.WhenStartedAsync();
        var deleteOperation = GetDeleteOperation(owner);

        // Act
        await deleteOperation.InvokeAsync(null, null, CancellationToken.None);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => !Directory.Exists(ownerDirectory) && !Directory.Exists(childDirectory));
        Assert.False(File.Exists(GetFullPath("Owner.json")));
        Assert.True(owner.IsStopped);
        Assert.True(child.IsStopped);
    }

    [Fact]
    public async Task WhenAnOwnerFileIsDeletedOnDisk_ThenItsFolderIsKept()
    {
        // Arrange
        var id = NewId();
        WriteFile("Owner.json", DataOwnerDevice.Serialize("owner", id));
        var storage = await StartApplicationAsync();
        var owner = Assert.IsType<DataOwnerDevice>(storage.Children["Owner"]);
        await owner.WhenStartedAsync();

        // Act
        File.Delete(GetFullPath("Owner.json"));
        await storage.ReconcileAsync();
        await owner.WhenStoppedAsync();
        WriteFile("Owner.json", DataOwnerDevice.Serialize("owner again", id));
        await storage.ReconcileAsync();

        // Assert
        var ownerAgain = Assert.IsType<DataOwnerDevice>(storage.Children["Owner"]);
        Assert.NotSame(owner, ownerAgain);
        Assert.Equal(GetSubjectFolder(id), await ownerAgain.WhenStartedAsync());
        Assert.Equal("owner", ownerAgain.StateReadAtStart);
    }

    [Fact]
    public async Task WhenTheStorageReconnects_ThenNoFolderIsDeleted()
    {
        // Arrange
        var id = NewId();
        WriteFile("Owner.json", DataOwnerDevice.Serialize("owner", id));
        var storage = await StartApplicationAsync();
        var owner = Assert.IsType<DataOwnerDevice>(storage.Children["Owner"]);
        var directory = await owner.WhenStartedAsync();
        var file = Path.Combine(directory, "data.txt");
        await File.WriteAllTextAsync(file, "data");

        // Act
        await storage.ConnectAsync(CancellationToken.None);

        // Assert
        var ownerAfterTheReconnect = Assert.IsType<DataOwnerDevice>(storage.Children["Owner"]);
        Assert.Equal(directory, await ownerAfterTheReconnect.WhenStartedAsync());
        Assert.True(File.Exists(file));
    }

    [Fact]
    public async Task WhenAnOwnerFileChanges_ThenTheNewInstanceReadsWhatTheOldOneWroteInStopAsync()
    {
        // Arrange
        var id = NewId();
        WriteFile("Owner.json", DataOwnerDevice.Serialize("old", id));
        var storage = await StartApplicationAsync();
        var oldOwner = Assert.IsType<DataOwnerDevice>(storage.Children["Owner"]);
        var directory = await oldOwner.WhenStartedAsync();

        // Act
        WriteFile("Owner.json", DataOwnerDevice.Serialize(typeof(ReplacedDataOwnerDevice), "new", id));
        await storage.ReconcileAsync();

        // Assert
        var newOwner = Assert.IsType<ReplacedDataOwnerDevice>(storage.Children["Owner"]);
        Assert.Equal(directory, await newOwner.WhenStartedAsync());
        Assert.True(oldOwner.IsStopped);
        Assert.Equal("old", newOwner.StateReadAtStart);
    }

    [Fact]
    public async Task WhenAnOwnerInANestedStorageAwaitsItsFolderInStartAsync_ThenStartupCompletes()
    {
        // Arrange
        var nestedDirectory = CreateTemporaryDirectory();
        var nestedOwnerFile = Path.Combine(nestedDirectory.FullName, "Owner.json");
        File.WriteAllText(nestedOwnerFile, DataOwnerDevice.Serialize("nested"));
        WriteFile("Nested.json", SerializeStorage(nestedDirectory.FullName));

        // Act
        var storage = await StartApplicationAsync();

        // Assert
        var nested = Assert.IsType<FluentStorageContainer>(storage.Children["Nested"]);
        await nested.InitialLoad.WaitAsync(TestTimeouts.Default);
        var owner = Assert.IsType<DataOwnerDevice>(nested.Children["Owner"]);
        var directory = await owner.WhenStartedAsync();
        Assert.Equal(GetSubjectFolder(owner.DataDirectoryId!), directory);
        Assert.True(Directory.Exists(directory));
        Assert.Contains(owner.DataDirectoryId!, await File.ReadAllTextAsync(nestedOwnerFile));
    }

    [Fact]
    public async Task WhenAFileHoldingAStorageIsDeleted_ThenTheFoldersOfTheOwnersInsideItAreKept()
    {
        // Arrange
        var nestedDirectory = CreateTemporaryDirectory();
        File.WriteAllText(Path.Combine(nestedDirectory.FullName, "Owner.json"), DataOwnerDevice.Serialize("nested", NewId()));
        WriteFile("Nested.json", SerializeStorage(nestedDirectory.FullName));
        WriteFile("Sibling.json", DataOwnerDevice.Serialize("sibling", NewId()));
        var storage = await StartApplicationAsync();
        var nested = Assert.IsType<FluentStorageContainer>(storage.Children["Nested"]);
        await nested.InitialLoad.WaitAsync(TestTimeouts.Default);
        var nestedOwner = Assert.IsType<DataOwnerDevice>(nested.Children["Owner"]);
        var sibling = Assert.IsType<DataOwnerDevice>(storage.Children["Sibling"]);
        var nestedOwnerDirectory = await nestedOwner.WhenStartedAsync();
        var siblingDirectory = await sibling.WhenStartedAsync();

        // Act
        await GetDeleteOperation(nested).InvokeAsync(null, null, CancellationToken.None);
        await nestedOwner.WhenStoppedAsync();

        // The deletion of the sibling starts after the nested owner stopped, so a deletion of the nested owner's folder
        // that the first delete started would have run before the sibling's folder is gone.
        await GetDeleteOperation(sibling).InvokeAsync(null, null, CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => !Directory.Exists(siblingDirectory));

        // Assert
        Assert.False(File.Exists(GetFullPath("Nested.json")));
        Assert.True(File.Exists(Path.Combine(nestedDirectory.FullName, "Owner.json")));
        Assert.True(Directory.Exists(nestedOwnerDirectory));
        Assert.Equal("nested", await File.ReadAllTextAsync(Path.Combine(nestedOwnerDirectory, DataOwnerDevice.StateFileName)));
    }

    private static MethodMetadata GetDeleteOperation(IInterceptorSubject subject)
        => subject.TryGetRegisteredSubject()!.GetDeleteOperation(browsableOnly: false)!;

    private static string NewId() => Guid.NewGuid().ToString("N");

    private string GetSubjectFolder(string id) => Path.Combine(_dataDirectory.FullName, HomeBlazePaths.SubjectsDirectory, id);

    /// <summary>
    /// Starts the hosted service handler and a root manager whose root configuration is a storage on
    /// <see cref="StorageTestBase.StorageDirectory"/>, and returns that storage once its first load has completed.
    /// </summary>
    private async Task<FluentStorageContainer> StartApplicationAsync()
    {
        var rootConfigurationPath = Path.Combine(_dataDirectory.FullName, "Root.json");
        await File.WriteAllTextAsync(rootConfigurationPath, SerializeStorage(StorageDirectory.FullName));
        var configuration = new Mock<IConfiguration>();
        configuration.Setup(value => value[HomeBlazePaths.RootConfigurationFileKey]).Returns(rootConfigurationPath);

        // Resolved first, as in the application: its constructor puts the subject data folders into the context.
        var services = CreateServices(configuration.Object);
        _rootManager = services.GetRequiredService<RootManager>();

        _host = Context!.GetServices<ILifecycleHandler>().OfType<IHostedService>().Single();
        await _host.StartAsync(CancellationToken.None);
        await _rootManager.StartAsync(CancellationToken.None);

        var root = Assert.IsType<FluentStorageContainer>(await _rootManager.RootLoaded.WaitAsync(TestTimeouts.Default));
        await root.InitialLoad.WaitAsync(TestTimeouts.Default);
        return root;
    }
}
