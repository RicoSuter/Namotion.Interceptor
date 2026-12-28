using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.Services;
using HomeBlaze.Services.Messaging;
using HomeBlaze.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.ZWave.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Testing;
using Namotion.ZWave;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing.Simulation;
using static Namotion.Devices.ZWave.Tests.Testing.ZWaveHubWaits;

namespace Namotion.Devices.ZWave.Tests;

/// <summary>Adds and removes a device with the storage and the JSON node cache of the application, across restarts.</summary>
public sealed class ZWaveHubStorageTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("zwave-storage-tests-");

    // The log of the storage of the current run, which tells when it saved the hub's file.
    private RecordingLogger<FluentStorageContainer> _storageLog = new();

    private string HubPath => Path.Combine(_directory.FullName, "Root", "Hub.json");

    public void Dispose() => _directory.Delete(recursive: true);

    [Fact]
    public async Task WhenADeviceIsAddedAndAnotherOneRemoved_ThenTheFilesHaveOnlyWhatTheyShouldAfterEachRestart()
    {
        // Arrange: devices 20 and 24 are named and interviewed, and another program then removes device 24.
        Directory.CreateDirectory(Path.GetDirectoryName(HubPath)!);
        await File.WriteAllTextAsync(HubPath, $$"""
            {
              "$type": "{{typeof(ZWaveHub).FullName}}",
              "portName": "/dev/serial/by-id/simulated",
              "homeId": {{SimulatedController.HomeId}},
              "deviceConfigurations": { "20": { "name": "Plug" }, "24": { "name": "Old lamp" } }
            }
            """);
        await RunAsync(new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(24)), async (hub, _) =>
        {
            await WaitForSwitchAsync(hub, 20, 0);
            await WaitForSwitchAsync(hub, 24, 0);
            Assert.Equal("Old lamp", hub.Devices[24].Title);
        });
        Assert.Equal([20, 24], ReadCachedNodeIds());

        // Act & Assert: a device of the same model gets number 24.
        var added = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(24));
        added.SetNetworkNodes(20);
        await RunAsync(added, async (hub, simulator) =>
        {
            await hub.StartPairingAsync(null, CancellationToken.None).WaitAsync(TestTimeouts.Default);
            simulator.FinishAdd(24);
            await WaitForSwitchAsync(hub, 24, 0);
            Assert.Equal("ZW090 (24)", hub.Devices[24].Title);
            await WaitForHubSavedAsync();
        });
        Assert.Equal(["20"], ReadConfiguredNodeIds());
        Assert.Single(added.Nodes[24].Received, item => item.Command is ManufacturerSpecificGet);
        Assert.Equal([20, 24], ReadCachedNodeIds());

        // After a restart, the new device needs no interview and has no old name. Then device 20 is removed.
        var removed = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(24));
        await RunAsync(removed, async (hub, simulator) =>
        {
            await WaitForSwitchAsync(hub, 24, 0);
            await WaitForReadyAsync(hub);
            Assert.Equal("ZW090 (24)", hub.Devices[24].Title);
            Assert.Equal("Plug", hub.Devices[20].Title);
            await hub.StartRemovingDeviceAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
            simulator.Management.SendProgress(SimulatedNetworkManagement.NodeFound);
            simulator.Management.SendNodeId(20);
            simulator.RemoveNetworkNode(20);
            simulator.Management.SendProgress(SimulatedNetworkManagement.Done);
            await AsyncTestHelpers.WaitUntilAsync(() => simulator.CountConnects() == 2 && hub.IsConnected && !hub.Devices.ContainsKey(20));
        });
        Assert.DoesNotContain(removed.Stick.ReceivedDataFrames, frame => frame.Function == FunctionId.RequestNodeInfo);
        Assert.Empty(ReadConfiguredNodeIds());
        Assert.Equal([24], ReadCachedNodeIds());
        Assert.Equal(SimulatedControllerMode.Idle, removed.Management.Mode);

        // After another restart, a device that gets number 20 another way has neither the old name nor the old interview.
        var last = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(24));
        await RunAsync(last, async (hub, _) =>
        {
            await WaitForSwitchAsync(hub, 20, 0);
            Assert.Equal("ZW090 (20)", hub.Devices[20].Title);
        });
        Assert.Single(last.Nodes[20].Received, item => item.Command is ManufacturerSpecificGet);
    }

    // Loads the hub from its file, as a start of the application does, and stops it once the action completed.
    private async Task RunAsync(SimulatedController simulator, Func<ZWaveHub, SimulatedController, Task> action)
    {
        var typeProvider = new TypeProvider().AddAssembly(typeof(FluentStorageContainer).Assembly).AddAssembly(typeof(ZWaveHub).Assembly);
        var typeRegistry = new SubjectTypeRegistry(typeProvider);
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        _storageLog = new RecordingLogger<FluentStorageContainer>();
        var context = SubjectContextFactory.Create(services);
        context.WithService<IDataDirectoryProvider>(() => new DataDirectory(_directory.FullName));
        services.AddSingleton(typeProvider);
        services.AddSingleton(typeRegistry);
        services.AddSingleton(context);
        services.AddSingleton<SubjectFactory>();
        services.AddSingleton<ConfigurableSubjectSerializer>();
        services.AddSingleton<EventBus>();
        services.AddSingleton<RootManager>();
        services.AddSingleton(provider => new SubjectPathResolver(context, () => provider.GetRequiredService<RootManager>().Root));
        await using var serviceProvider = services.BuildServiceProvider();
        context.AddService<ISubjectPathResolver>(serviceProvider.GetRequiredService<SubjectPathResolver>());
        using var storage = new FluentStorageContainer(typeRegistry, serviceProvider.GetRequiredService<ConfigurableSubjectSerializer>(), serviceProvider, _storageLog)
        {
            ConnectionString = Path.GetDirectoryName(HubPath)!,
            EnableFileWatching = false
        };
        ((IInterceptorSubject)storage).Context.AddFallbackContext(context);
        await storage.ConnectAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);

        var hub = Assert.Single(storage.Children.Values.OfType<ZWaveHub>());
        hub.TimeProvider = simulator.Time;
        hub.TransportFactory = _ => simulator;
        await using var running = await ZWaveTestHost.StartAsync(hub);
        await WaitForReadyAsync(hub);
        await action(hub, simulator);
    }

    // The hub saves a deleted configuration in the background. The file is read only once that save is done: the storage
    // writes it with an exclusive lock, so a read meanwhile fails, and a read that holds the file makes the save fail.
    private Task WaitForHubSavedAsync() =>
        AsyncTestHelpers.WaitUntilAsync(() => _storageLog.Entries.Any(entry => entry.Message == "Saved subject to storage: Hub.json"));

    private string[] ReadConfiguredNodeIds()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(HubPath));
        return [.. document.RootElement.GetProperty("deviceConfigurations").EnumerateObject().Select(entry => entry.Name)];
    }

    private int[] ReadCachedNodeIds()
    {
        var path = Assert.Single(Directory.GetFiles(Path.Combine(_directory.FullName, "ZWave", "NodeCache"), "*.json"));
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return [.. document.RootElement.GetProperty("nodes").EnumerateArray().Select(node => node.GetProperty("nodeId").GetInt32())];
    }

    private sealed class DataDirectory(string path) : IDataDirectoryProvider
    {
        string IDataDirectoryProvider.DataDirectory { get; } = path;
    }
}
