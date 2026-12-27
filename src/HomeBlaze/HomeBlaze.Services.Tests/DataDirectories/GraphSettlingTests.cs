using HomeBlaze.Services.DataDirectories;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Services.Tests.DataDirectories;

public class GraphSettlingTests : IDisposable
{
    private readonly List<IDisposable> _disposables = [];
    private readonly string _configurationFile = Path.Combine(Path.GetTempPath(), $"homeblaze-root-{Guid.NewGuid():N}.json");

    [Fact]
    public async Task WhenTheRootIsLoadedAndEveryStorageLoaded_ThenSettlingCompletes()
    {
        // Arrange
        var (rootManager, dataDirectories) = await StartRootManagerAsync();
        var root = (FakeStorageSubject)await rootManager.RootLoaded.WaitAsync(TestTimeouts.Default);
        var nested = new FakeStorageSubject();
        root.Children = new Dictionary<string, IInterceptorSubject> { ["nested"] = nested };

        // Act
        var settling = WaitForSettledAsync(rootManager, dataDirectories);
        root.CompleteInitialLoad();
        nested.CompleteInitialLoad();

        // Assert
        await settling.WaitAsync(TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenAStorageAppearsInAnotherStoragesFirstLoad_ThenSettlingWaitsForItToo()
    {
        // Arrange
        var (rootManager, dataDirectories) = await StartRootManagerAsync();
        var root = (FakeStorageSubject)await rootManager.RootLoaded.WaitAsync(TestTimeouts.Default);
        var settling = WaitForSettledAsync(rootManager, dataDirectories);
        await AsyncTestHelpers.WaitUntilAsync(() => root.InitialLoadReadCount > 0);

        // Act
        var nested = new FakeStorageSubject();
        root.Children = new Dictionary<string, IInterceptorSubject> { ["nested"] = nested };
        root.CompleteInitialLoad();
        await AsyncTestHelpers.WaitUntilAsync(() => nested.InitialLoadReadCount > 0);
        var completedBeforeTheNestedStorageLoaded = settling.IsCompleted;
        nested.CompleteInitialLoad();

        // Assert
        Assert.False(completedBeforeTheNestedStorageLoaded);
        await settling.WaitAsync(TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenAStorageLeavesTheGraphBeforeItLoaded_ThenSettlingDoesNotWaitForIt()
    {
        // Arrange
        var (rootManager, dataDirectories) = await StartRootManagerAsync();
        var root = (FakeStorageSubject)await rootManager.RootLoaded.WaitAsync(TestTimeouts.Default);
        var nested = new FakeStorageSubject();
        root.Children = new Dictionary<string, IInterceptorSubject> { ["nested"] = nested };
        var settling = WaitForSettledAsync(rootManager, dataDirectories);
        root.CompleteInitialLoad();
        await AsyncTestHelpers.WaitUntilAsync(() => nested.InitialLoadReadCount > 0);
        var completedWhileTheNestedStorageWasInTheGraph = settling.IsCompleted;

        // Act
        root.Children = new Dictionary<string, IInterceptorSubject>();

        // Assert
        Assert.False(completedWhileTheNestedStorageWasInTheGraph);
        await settling.WaitAsync(TestTimeouts.Default);
        Assert.False(nested.InitialLoad.IsCompleted);
    }

    [Fact]
    public async Task WhenStoragesHaveNotLoaded_ThenThePendingLoadsNameTheirPaths()
    {
        // Arrange
        var (rootManager, _) = await StartRootManagerAsync();
        var root = (FakeStorageSubject)await rootManager.RootLoaded.WaitAsync(TestTimeouts.Default);
        var loaded = new FakeStorageSubject();
        root.Children = new Dictionary<string, IInterceptorSubject> { ["nested"] = new FakeStorageSubject(), ["loaded"] = loaded };
        loaded.CompleteInitialLoad();

        // Act
        var pendingLoads = GraphSettling.DescribePendingLoads(rootManager);

        // Assert
        Assert.Equal(["/", "/Children[nested]"], pendingLoads.Order());
    }

    [Fact]
    public void WhenTheRootIsNotLoaded_ThenThePendingLoadsNameTheRootConfiguration()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithRegistry().WithLifecycle();
        var rootManager = CreateRootManager(context);

        // Act
        var pendingLoads = GraphSettling.DescribePendingLoads(rootManager);

        // Assert
        Assert.Equal(["the root configuration"], pendingLoads);
    }

    [Fact]
    public void WhenTheRegistryIsAddedAfterTheDataDirectories_ThenTheRegistryHandlesLifecycleChangesFirst()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithLifecycle();
        CreateRootManager(context);

        // Act
        context.WithRegistry();

        // Assert
        var handlers = context.GetServices<ILifecycleHandler>().ToList();
        var registryIndex = handlers.FindIndex(handler => handler is SubjectRegistry);
        var dataDirectoriesIndex = handlers.FindIndex(handler => handler is SubjectDataDirectories);
        Assert.True(registryIndex >= 0);
        Assert.True(registryIndex < dataDirectoriesIndex);
    }

    private static Task WaitForSettledAsync(RootManager rootManager, SubjectDataDirectories dataDirectories)
    {
        return GraphSettling.WaitAsync(rootManager, () => dataDirectories.StorageLeftGraph, CancellationToken.None);
    }

    private async Task<(RootManager RootManager, SubjectDataDirectories DataDirectories)> StartRootManagerAsync()
    {
        await File.WriteAllTextAsync(_configurationFile, $$"""
            {
              "$type": "{{typeof(FakeStorageSubject).FullName}}"
            }
            """);

        var context = InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithLifecycle();

        var rootManager = CreateRootManager(context);
        await rootManager.StartAsync(CancellationToken.None);
        return (rootManager, context.TryGetService<SubjectDataDirectories>()!);
    }

    private RootManager CreateRootManager(IInterceptorSubjectContext context)
    {
        var typeProvider = new TypeProvider();
        typeProvider.AddTypes([typeof(FakeStorageSubject)]);

        var typeRegistry = new SubjectTypeRegistry(typeProvider);
        var serviceProvider = new ServiceCollection().BuildServiceProvider();
        var serializer = new ConfigurableSubjectSerializer(typeProvider, serviceProvider);

        var configuration = new Mock<IConfiguration>();
        configuration
            .Setup(instance => instance[HomeBlazePaths.RootConfigurationFileKey])
            .Returns(_configurationFile);

        RootManager? rootManager = null;
        var pathResolver = new SubjectPathResolver(context, () => rootManager!.Root);
        rootManager = new RootManager(typeRegistry, serializer, context, pathResolver, new HomeBlaze.Services.Messaging.EventBus(), configuration.Object);

        _disposables.Add(serviceProvider);
        _disposables.Add(rootManager);
        return rootManager;
    }

    public void Dispose()
    {
        foreach (var disposable in _disposables)
        {
            disposable.Dispose();
        }

        File.Delete(_configurationFile);
    }
}
