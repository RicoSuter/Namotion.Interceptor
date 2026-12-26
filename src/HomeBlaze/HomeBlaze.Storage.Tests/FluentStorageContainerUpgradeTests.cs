using System.Text;
using HomeBlaze.Samples;
using HomeBlaze.Services;
using HomeBlaze.Storage.Files;
using HomeBlaze.Storage.Internal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Storage.Tests;

/// <summary>
/// Tests that a JSON file whose type cannot be created is an <see cref="UnknownSubject"/> placeholder, which the storage
/// replaces once the type is loaded, and that pages show the blocks of types that are loaded later.
/// </summary>
public class FluentStorageContainerUpgradeTests : StorageTestBase
{
    private const string MotorJson = """{ "$type": "HomeBlaze.Samples.Motor" }""";

    private const string MotorBlockPage = "# Dashboard\n\n:: HomeBlaze.Samples.Motor#motor Name=\"Embedded Motor\"\n::\n";

    [Fact]
    public async Task WhenTypeIsAddedLater_ThenUnknownSubjectIsUpgradedAtSamePath()
    {
        // Arrange
        WriteFile("Devices/Motor1.json", MotorJson);
        var storage = await ConnectAsync(configure: null, withSampleTypes: false);
        var folder = Assert.IsType<VirtualFolder>(storage.Children["Devices"]);
        var placeholder = Assert.IsType<UnknownSubject>(folder.Children["Motor1"]);
        Assert.Equal("HomeBlaze.Samples.Motor", placeholder.TypeName);
        Assert.Equal(UnknownSubject.TypeNotLoadedReason, placeholder.Reason);

        // Act
        TypeProvider!.AddAssembly(typeof(Motor).Assembly);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() =>
            ((VirtualFolder)storage.Children["Devices"]).Children.TryGetValue("Motor1", out var subject) && subject is Motor);
    }

    [Fact]
    public async Task WhenUnknownSubjectIsRewrittenWithKnownType_ThenItIsRecreated()
    {
        // Arrange
        WriteFile("Motor1.json", """{ "$type": "HomeBlaze.Samples.Motorr" }""");
        var storage = await ConnectAsync();
        var placeholder = Assert.IsType<UnknownSubject>(storage.Children["Motor1"]);

        // Act
        await placeholder.WriteAsync(ToStream(MotorJson), CancellationToken.None);

        // Assert
        Assert.IsType<Motor>(storage.Children["Motor1"]);
    }

    [Fact]
    public async Task WhenInvalidJsonPlaceholderIsRewrittenWithValidJson_ThenItIsRecreated()
    {
        // Arrange
        WriteFile("Motor1.json", """{ "$type": "HomeBlaze.Samples.Motor", """);
        var storage = await ConnectAsync();
        var placeholder = Assert.IsType<UnknownSubject>(storage.Children["Motor1"]);
        Assert.Equal(string.Empty, placeholder.TypeName);
        Assert.StartsWith("Invalid JSON", placeholder.Reason);

        // Act
        await placeholder.WriteAsync(ToStream(MotorJson), CancellationToken.None);

        // Assert
        Assert.IsType<Motor>(storage.Children["Motor1"]);
    }

    [Fact]
    public async Task WhenUnknownSubjectFileChangesOnDisk_ThenAPassRecreatesIt()
    {
        // Arrange
        WriteFile("Motor1.json", """{ "$type": "HomeBlaze.Samples.Motorr" }""");
        var storage = await ConnectAsync();
        Assert.IsType<UnknownSubject>(storage.Children["Motor1"]);

        // Act
        WriteFile("Motor1.json", MotorJson);
        await storage.ReconcileAsync(Named("Motor1.json"));

        // Assert
        Assert.IsType<Motor>(storage.Children["Motor1"]);
    }

    [Fact]
    public async Task WhenPlaceholderIsRewrittenWithAnotherUnknownType_ThenInstanceIsKeptAndUpdated()
    {
        // Arrange
        WriteFile("Sensor1.json", """{ "$type": "MyCompany.Sensor" }""");
        var storage = await ConnectAsync();
        var placeholder = Assert.IsType<UnknownSubject>(storage.Children["Sensor1"]);

        // Act
        await placeholder.WriteAsync(ToStream("""{ "$type": "MyCompany.OtherSensor" }"""), CancellationToken.None);

        // Assert
        Assert.Same(placeholder, storage.Children["Sensor1"]);
        Assert.Equal("MyCompany.OtherSensor", placeholder.TypeName);
    }

    [Fact]
    public async Task WhenTypesChange_ThenPlainJsonFilesAndUnresolvedPlaceholdersAreKept()
    {
        // Arrange
        WriteFile("Data.json", """{ "name": "plain data" }""");
        WriteFile("Sensor1.json", """{ "$type": "MyCompany.Sensor" }""");
        var storage = await ConnectAsync(configure: null, withSampleTypes: false);
        var jsonFile = Assert.IsType<JsonFile>(storage.Children["Data.json"]);
        var placeholder = Assert.IsType<UnknownSubject>(storage.Children["Sensor1"]);

        // Act
        TypeProvider!.AddAssembly(typeof(Motor).Assembly);
        await storage.UpgradeAsync(storage.Connection);

        // Assert
        Assert.Same(jsonFile, storage.Children["Data.json"]);
        Assert.Same(placeholder, storage.Children["Sensor1"]);
    }

    [Fact]
    public async Task WhenStorageIsStopped_ThenTypesChangedDoesNotUpgradeItsPlaceholders()
    {
        // Arrange
        WriteFile("Motor1.json", MotorJson);
        var storage = CreateStorage(withSampleTypes: false);
        await storage.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => storage.Children.ContainsKey("Motor1"));
        await storage.StopAsync(CancellationToken.None);

        // Act
        TypeProvider!.AddAssembly(typeof(Motor).Assembly);

        // Assert
        await storage.Connection.Worker.RunAsync(_ => Task.CompletedTask, CancellationToken.None);
        Assert.IsType<UnknownSubject>(storage.Children["Motor1"]);
    }

    [Fact]
    public async Task WhenStorageStarts_ThenStartupStaysOpenUntilItsFirstPassFinished()
    {
        // Arrange
        WriteFile("Motor1.json", MotorJson);
        PausableStore? client = null;
        Task? listingReached = null;
        var storage = CreateStorage(configure: container => container.ClientDecorator = inner =>
        {
            client = new PausableStore(inner);
            listingReached = client.PauseNext(nameof(PausableStore.ListObjects));
            return client;
        });
        var gate = Context!.GetService<StartupGate>();
        gate.CompleteRootLoad();

        // Act
        var host = await StartHostAsync();
        try
        {
            await AsyncTestHelpers.WaitUntilAsync(() => Volatile.Read(ref listingReached) is not null);
            await listingReached!;

            // Assert
            Assert.False(gate.Completed.IsCompleted);
            client!.Release();
            await gate.Completed.WaitAsync(TestTimeouts.Default);
            Assert.IsType<Motor>(storage.Children["Motor1"]);
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task WhenTypesChange_ThenStartupStaysOpenUntilThePlaceholdersAreUpgraded()
    {
        // Arrange
        WriteFile("Motor1.json", MotorJson);
        var storage = CreateStorage(withSampleTypes: false);
        var gate = Context!.GetService<StartupGate>();

        // Stands in for a plugin provider whose first load adds the types.
        var providerDeferral = gate.Defer();
        gate.CompleteRootLoad();
        var host = await StartHostAsync();
        try
        {
            await AsyncTestHelpers.WaitUntilAsync(() => storage.ExecuteTask is { IsCompleted: true });
            Assert.IsType<UnknownSubject>(storage.Children["Motor1"]);
            var workerGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var blockingItem = storage.Connection.Worker.RunAsync(_ => workerGate.Task, CancellationToken.None);

            // Act
            TypeProvider!.AddAssembly(typeof(Motor).Assembly);
            providerDeferral.Dispose();

            // Assert
            Assert.False(gate.Completed.IsCompleted);
            workerGate.SetResult();
            await blockingItem;
            await gate.Completed.WaitAsync(TestTimeouts.Default);
            Assert.IsType<Motor>(storage.Children["Motor1"]);
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task WhenTypeOfPageBlockIsAddedLater_ThenTheBlockSubjectAppears()
    {
        // Arrange
        WriteFile("Dashboard.md", MotorBlockPage);
        var storage = await ConnectAsync(configure: null, withSampleTypes: false);
        var page = Assert.IsType<MarkdownFile>(storage.Children["Dashboard.md"]);
        Assert.Contains("HomeBlaze.Samples.Motor", page.UnresolvedSubjectTypeNames);
        Assert.DoesNotContain(page.Children.Values, subject => subject is Motor);

        // Act
        TypeProvider!.AddAssembly(typeof(Motor).Assembly);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() =>
            page.Children.Values.Any(subject => subject is Motor { Name: "Embedded Motor" }));
        Assert.Empty(page.UnresolvedSubjectTypeNames);
    }

    [Fact]
    public async Task WhenTypeOfPageBlockIsNotLoaded_ThenItIsWarnedOncePerPageAndType()
    {
        // Arrange
        WriteFile("Dashboard.md", MotorBlockPage);
        var logger = new CapturingLogger<MarkdownContentParser>();
        var storage = await ConnectAsync(
            configure: null,
            withSampleTypes: false,
            configureServices: services => services.AddSingleton<ILogger<MarkdownContentParser>>(logger));
        var page = Assert.IsType<MarkdownFile>(storage.Children["Dashboard.md"]);

        // Act
        await page.OnFileChangedAsync(CancellationToken.None);

        // Assert
        Assert.Equal(1, logger.CountMessages("HomeBlaze.Samples.Motor"));
    }

    [Fact]
    public async Task WhenTypeOfPageBlockIsMissingDuringStartup_ThenItIsWarnedOnlyIfStillMissingAfterStartup()
    {
        // Arrange
        WriteFile("Dashboard.md", MotorBlockPage);
        var parserLogger = new CapturingLogger<MarkdownContentParser>();
        var storageLogger = new CapturingLogger<FluentStorageContainer>();
        var storage = CreateStorage(
            logger: storageLogger,
            withSampleTypes: false,
            configureServices: services => services.AddSingleton<ILogger<MarkdownContentParser>>(parserLogger));
        var gate = Context!.GetService<StartupGate>();

        // Act
        var host = await StartHostAsync();
        try
        {
            await AsyncTestHelpers.WaitUntilAsync(() => storage.ExecuteTask is { IsCompleted: true });

            // Assert
            Assert.Equal(1, parserLogger.CountMessages("HomeBlaze.Samples.Motor", LogLevel.Information));
            Assert.Equal(0, parserLogger.CountMessages("HomeBlaze.Samples.Motor", LogLevel.Warning));
            Assert.Equal(0, storageLogger.CountMessages("HomeBlaze.Samples.Motor", LogLevel.Warning));

            gate.CompleteRootLoad();
            await AsyncTestHelpers.WaitUntilAsync(() => storageLogger.CountMessages("HomeBlaze.Samples.Motor", LogLevel.Warning) == 1);
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
        }
    }

    // The hosted service handler of the context. Started, it starts the storage and the subjects that are hosted services.
    private async Task<IHostedService> StartHostAsync()
    {
        var host = Context!.GetServices<ILifecycleHandler>().OfType<IHostedService>().Single();
        await host.StartAsync(CancellationToken.None);
        return host;
    }

    private Task<FluentStorageContainer> ConnectAsync(
        Action<FluentStorageContainer>? configure,
        bool withSampleTypes,
        Action<IServiceCollection>? configureServices = null)
    {
        var storage = CreateStorage(configure: configure, withSampleTypes: withSampleTypes, configureServices: configureServices);
        return ConnectStorageAsync(storage);
    }

    private static async Task<FluentStorageContainer> ConnectStorageAsync(FluentStorageContainer storage)
    {
        await storage.ConnectAsync(CancellationToken.None);
        return storage;
    }

    private static MemoryStream ToStream(string content) => new(Encoding.UTF8.GetBytes(content));
}
