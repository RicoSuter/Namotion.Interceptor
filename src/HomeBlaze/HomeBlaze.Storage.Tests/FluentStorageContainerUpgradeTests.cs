using System.Reflection;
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
        var storage = await ConnectAsync(withSampleTypes: false);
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

    [Theory]
    [InlineData("""{ "$type": "HomeBlaze.Samples.Motorr" }""", "HomeBlaze.Samples.Motorr", UnknownSubject.TypeNotLoadedReason)]
    [InlineData("""{ "$type": "HomeBlaze.Samples.Motor", """, "", "Invalid JSON")]
    public async Task WhenPlaceholderIsRewrittenWithAKnownType_ThenItIsRecreated(string content, string typeName, string reasonStart)
    {
        // Arrange
        WriteFile("Motor1.json", content);
        var storage = await ConnectAsync();
        var placeholder = Assert.IsType<UnknownSubject>(storage.Children["Motor1"]);
        Assert.Equal(typeName, placeholder.TypeName);
        Assert.StartsWith(reasonStart, placeholder.Reason);

        // Act
        await placeholder.WriteAsync(ToStream(MotorJson), CancellationToken.None);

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
        var storage = await ConnectAsync(withSampleTypes: false);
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
        var gate = Context!.GetService<StartupGate>();
        var testDeferral = gate.Defer();
        gate.CompleteRootLoad();
        var host = await StartHostAsync();
        var workerGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await AsyncTestHelpers.WaitUntilAsync(() => storage.ExecuteTask is { IsCompleted: true });
            Assert.IsType<UnknownSubject>(storage.Children["Motor1"]);
            await storage.StopAsync(CancellationToken.None);

            // A subscribed storage takes its startup deferral while the types are added, and cannot release it
            // while its worker is blocked.
            var blockingItem = storage.Connection.Worker.RunAsync(_ => workerGate.Task, CancellationToken.None);

            // Act
            TypeProvider!.AddAssembly(typeof(Motor).Assembly);
            testDeferral.Dispose();

            // Assert
            await gate.Completed.WaitAsync(TestTimeouts.Default);
            workerGate.SetResult();
            await blockingItem;
            Assert.IsType<UnknownSubject>(storage.Children["Motor1"]);
        }
        finally
        {
            workerGate.TrySetResult();
            await host.StopAsync(CancellationToken.None);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAConnectPublishesWhileTheStorageStopsOrIsDisposed_ThenItIsNotSubscribedToTypeChanges(bool isDisposed)
    {
        // Arrange
        var storage = await ConnectAsync(withSampleTypes: false);
        Assert.True(IsSubscribedToTypeChanges(storage));
        var connectionLock = (Lock)typeof(FluentStorageContainer)
            .GetField("_connectionLock", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(storage)!;
        var subscribeToTypeChanges = typeof(FluentStorageContainer)
            .GetMethod("SubscribeToTypeChanges", BindingFlags.Instance | BindingFlags.NonPublic)!;

        // Act
        var race = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
        {
            Thread stopping;
            lock (connectionLock)
            {
                stopping = new Thread(() =>
                {
                    if (isDisposed)
                    {
                        storage.Dispose();
                    }
                    else
                    {
                        storage.StopAsync(CancellationToken.None).GetAwaiter().GetResult();
                    }
                })
                {
                    IsBackground = true,
                    Name = "stopping storage"
                };
                stopping.Start();

                // Waits until the stop waits for the lock, then does what a connect that publishes its
                // connection does under that lock before the storage is marked stopped.
                Assert.True(SpinWait.SpinUntil(
                    () => (stopping.ThreadState & ThreadState.WaitSleepJoin) != 0, TestTimeouts.Default));
                subscribeToTypeChanges.Invoke(storage, null);
            }

            Assert.True(stopping.Join(TestTimeouts.Default));
        });
        await race.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(IsSubscribedToTypeChanges(storage));
    }

    [Fact]
    public async Task WhenTheStorageFailsDuringTheUpgrade_ThenTheNextPassUpgradesThePlaceholders()
    {
        // Arrange: without a periodic pass, so that only the retry of the failed upgrade starts one.
        WriteFile("Motor1.json", MotorJson);
        WriteFile("Motor2.json", MotorJson);
        var timeProvider = new ManualTimeProvider();
        PausableStore? client = null;
        var storage = await ConnectAsync(
            configure: container =>
            {
                container.TimeProvider = timeProvider;
                container.ReconcileIntervalSeconds = 0;
                container.ClientDecorator = inner => client = new PausableStore(inner);
            },
            withSampleTypes: false);
        Assert.IsType<UnknownSubject>(storage.Children["Motor1"]);
        Assert.IsType<UnknownSubject>(storage.Children["Motor2"]);
        client!.RunBeforeOpenRead(1, () => throw new StorageUnresponsiveException(
            "The storage did not answer in time.", storage.Connection.Client, isRefusal: false));

        // Act
        TypeProvider!.AddAssembly(typeof(Motor).Assembly);

        // Assert
        await WaitWhileClockRunsAsync(timeProvider, () =>
            storage.Children["Motor1"] is Motor && storage.Children["Motor2"] is Motor);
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
        var storage = await ConnectAsync(withSampleTypes: false);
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
    public async Task WhenTypesAreAdded_ThenAPageWithoutContentMissesNoneAndLogsNoFailure()
    {
        // Arrange
        WriteFile("Empty.md", "");
        WriteFile("Motor1.json", MotorJson);
        var logger = new RecordingLogger<FluentStorageContainer>();
        var storage = CreateStorage(logger: logger, withSampleTypes: false);
        await storage.ConnectAsync(CancellationToken.None);
        var page = Assert.IsType<MarkdownFile>(storage.Children["Empty.md"]);

        // Act
        TypeProvider!.AddAssembly(typeof(Motor).Assembly);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => storage.Children.TryGetValue("Motor1", out var subject) && subject is Motor);
        Assert.Empty(page.UnresolvedSubjectTypeNames);
        Assert.DoesNotContain(logger.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.Contains("Empty.md"));
    }

    [Fact]
    public async Task WhenTypeOfPageBlockIsMissingDuringStartup_ThenItIsLoggedOncePerPageAndTypeAndWarnedOnlyIfStillMissingAfterStartup()
    {
        // Arrange
        WriteFile("Dashboard.md", MotorBlockPage);
        var parserLogger = new RecordingLogger<MarkdownContentParser>();
        var storageLogger = new RecordingLogger<FluentStorageContainer>();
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
            await Assert.IsType<MarkdownFile>(storage.Children["Dashboard.md"]).OnFileChangedAsync(CancellationToken.None);

            // Assert
            Assert.Equal(1, CountMotorMessages(parserLogger));
            Assert.Equal(1, CountMotorMessages(parserLogger, LogLevel.Information));
            Assert.Equal(0, CountMotorMessages(parserLogger, LogLevel.Warning));
            Assert.Equal(0, CountMotorMessages(storageLogger, LogLevel.Warning));

            gate.CompleteRootLoad();
            await AsyncTestHelpers.WaitUntilAsync(() => CountMotorMessages(storageLogger, LogLevel.Warning) == 1);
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

    [Fact]
    public async Task WhenTypesAreStillMissingAfterStartup_ThenEachFileIsWarnedAboutOnce()
    {
        // Arrange
        WriteFile("Sensor.json", """{ "$type": "MyCompany.Sensor" }""");
        WriteFile("Broken.json", """{ "$type": """);
        WriteFile("Device.json", $$"""
            { "$type": "{{typeof(NestingDevice).FullName}}", "child": { "$type": "HomeBlaze.Samples.Motor" } }
            """);
        var logger = new RecordingLogger<FluentStorageContainer>();
        var storage = CreateStorage(logger: logger, withSampleTypes: false);
        TypeProvider!.AddTypes([typeof(NestingDevice)]);
        var host = await StartHostAsync();
        try
        {
            await AsyncTestHelpers.WaitUntilAsync(() => storage.ExecuteTask is { IsCompleted: true });
            Assert.DoesNotContain(logger.Entries, entry => entry.Level >= LogLevel.Warning);

            // Act
            Context!.GetService<StartupGate>().CompleteRootLoad();

            // Assert
            await AsyncTestHelpers.WaitUntilAsync(() => logger.Entries.Count(entry => entry.Level == LogLevel.Warning) == 3);
            Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.Contains("MyCompany.Sensor"));
            Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.Contains("completed. Invalid JSON"));
            Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.Contains("HomeBlaze.Samples.Motor"));
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
        }
    }

    private bool IsSubscribedToTypeChanges(FluentStorageContainer storage)
    {
        var handler = (EventHandler?)typeof(TypeProvider)
            .GetField(nameof(TypeProvider.TypesChanged), BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(TypeProvider);
        return handler?.GetInvocationList().Any(invocation => ReferenceEquals(invocation.Target, storage)) == true;
    }

    private static int CountMotorMessages(RecordingLogger logger, LogLevel? level = null) => logger.Entries.Count(entry =>
        entry.Message.Contains("HomeBlaze.Samples.Motor", StringComparison.Ordinal) && (level is null || entry.Level == level));

    private static MemoryStream ToStream(string content) => new(Encoding.UTF8.GetBytes(content));
}
