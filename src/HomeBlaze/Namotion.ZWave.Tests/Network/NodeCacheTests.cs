using System.Collections.Immutable;
using Namotion.Interceptor.Testing;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.DeviceDatabase;
using Namotion.ZWave.NodeCache;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Network;

public class NodeCacheTests
{
    [Fact]
    public async Task WhenAnInterviewedNetworkIsConnectedAgainWithItsCache_ThenTheNodeIsCompleteAtOnceAndOnlyItsValuesAreRead()
    {
        // Arrange
        var cache = new MemoryNodeCache();
        await InterviewAsync(cache, SimulatedNodes.BinarySwitch(20));
        var second = new SimulatedController(SimulatedNodes.BinarySwitch(20));

        // Act
        await using var reconnected = await second.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache }).WaitAsync(TestTimeouts.Default);
        var stageAtConnect = reconnected.Nodes[20].InterviewStage;
        var descriptionAtConnect = reconnected.Nodes[20].DeviceDescription;
        reconnected.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => second.Nodes[20].Received.Any(item => item.Command is SwitchBinaryGet));

        // Assert
        Assert.Equal(ZWaveInterviewStage.Complete, stageAtConnect);
        Assert.Equal("ZW090", descriptionAtConnect?.Label);
        Assert.Equal((ushort)0x0086, reconnected.Nodes[20].ManufacturerId);
        Assert.Equal(1, reconnected.Nodes[20].Endpoints[0].SupportedCommandClasses[ZWaveCommandClassId.SwitchBinary]);
        Assert.DoesNotContain(second.Stick.ReceivedDataFrames, frame => frame.Function == FunctionId.RequestNodeInfo);
        Assert.DoesNotContain(second.Nodes[20].Received, item => item.Command.CommandClass == ZWaveCommandClassId.NoOperation || item.Command is ManufacturerSpecificGet or VersionGet or VersionCommandClassGet);
    }

    [Fact]
    public async Task WhenACachedCompleteNodeIsConnectedAgain_ThenItsOutcomeIsCompleteFromTheConnectOnAlsoWhileItsValuesAreRead()
    {
        // Arrange
        var cache = new MemoryNodeCache();
        await InterviewAsync(cache, SimulatedNodes.SleepingSensor(21));
        var second = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var reconnected = await second.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache }).WaitAsync(TestTimeouts.Default);
        var outcomeAtConnect = reconnected.Nodes[21].InterviewOutcome;
        var changes = 0;
        reconnected.InterviewOutcomeChanged += (_, _) => Interlocked.Increment(ref changes);

        // Act
        reconnected.StartInterview();
        second.WakeUp(21);
        await AsyncTestHelpers.WaitUntilAsync(() => reconnected.Nodes[21].State.IsDynamicRefreshDone);

        // Assert
        Assert.Equal(ZWaveInterviewOutcome.Complete, outcomeAtConnect);
        Assert.Equal(ZWaveInterviewOutcome.Complete, reconnected.Nodes[21].InterviewOutcome);
        Assert.Equal(0, Volatile.Read(ref changes));
    }

    [Fact]
    public async Task WhenANodeIsReinterviewed_ThenTheNodeCacheKeepsItsEntryUntilTheNewInterviewCompletes()
    {
        // Arrange
        var cache = new MemoryNodeCache();
        await InterviewAsync(cache, SimulatedNodes.SleepingSensor(21));
        var second = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        var reconnected = await second.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache }).WaitAsync(TestTimeouts.Default);
        reconnected.StartInterview();
        var reinterview = reconnected.Nodes[21].ReinterviewAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => reconnected.Nodes[21].InterviewStage == ZWaveInterviewStage.ProtocolInfo);

        // Act
        await reconnected.DisposeAsync().AsTask().WaitAsync(TestTimeouts.Default);

        // Assert
        await Assert.ThrowsAsync<ObjectDisposedException>(() => reinterview.WaitAsync(TestTimeouts.Default));
        var entry = Assert.Single(cache.Saved!.Nodes);
        Assert.Equal(ZWaveInterviewStage.Complete, entry.InterviewStage);
        Assert.NotEmpty(entry.Endpoints[0].CapabilityReports);
    }

    [Fact]
    public async Task WhenAReinterviewCompletes_ThenTheNodeCacheHoldsTheNewFacts()
    {
        // Arrange
        var cache = new MemoryNodeCache();
        await InterviewAsync(cache, SimulatedNodes.BinarySwitch(20));
        var updated = SimulatedNodes.BinarySwitch(20)
            .AnswersVersions(new() { [ZWaveCommandClassId.SwitchBinary] = 1, [ZWaveCommandClassId.ManufacturerSpecific] = 2, [ZWaveCommandClassId.Version] = 2 }, firmware: (3, 4));
        var second = new SimulatedController(updated);
        await using (var reconnected = await second.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache }).WaitAsync(TestTimeouts.Default))
        {
            reconnected.StartInterview();

            // Act
            await reconnected.Nodes[20].ReinterviewAsync().WaitAsync(TestTimeouts.Default);
        }

        // Assert
        var third = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var restored = await third.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache }).WaitAsync(TestTimeouts.Default);
        Assert.Equal(ZWaveInterviewStage.Complete, restored.Nodes[20].InterviewStage);
        Assert.Equal(new ZWaveVersion(3, 4), restored.Nodes[20].FirmwareVersion);
    }

    [Fact]
    public async Task WhenACachedSleepingNodeIsConnectedAgain_ThenItIsCompleteAndRefreshedAtItsWakeUp()
    {
        // Arrange
        var cache = new MemoryNodeCache();
        await InterviewAsync(cache, SimulatedNodes.SleepingSensor(21));
        var second = new SimulatedController(SimulatedNodes.SleepingSensor(21));

        // Act
        await using var reconnected = await second.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache }).WaitAsync(TestTimeouts.Default);
        reconnected.StartInterview();
        second.WakeUp(21);
        await AsyncTestHelpers.WaitUntilAsync(() => second.Nodes[21].Received.Any(item => item.Command is BatteryGet));

        // Assert
        Assert.Equal(ZWaveInterviewStage.Complete, reconnected.Nodes[21].InterviewStage);
        Assert.NotNull(reconnected.Nodes[21].Endpoints[0].SensorMultilevel.SupportedSensors);
        Assert.Contains(second.Nodes[21].Received, item => item.Command is SensorMultilevelGet);
        Assert.DoesNotContain(second.Nodes[21].Received, item => item.Command is SensorMultilevelSupportedGetSensor or WakeUpIntervalGet or ManufacturerSpecificGet);
    }

    [Fact]
    public async Task WhenTheCachedProtocolInfoDiffers_ThenTheNodeIsInterviewedAgain()
    {
        // Arrange
        var cache = new MemoryNodeCache();
        await InterviewAsync(cache, SimulatedNodes.BinarySwitch(20));
        var replaced = new SimulatedNode(20, [0xD3, 0x9C, 0x01, 0x04, 0x11, 0x01], ZWaveCommandClassId.SwitchMultilevel);
        var second = new SimulatedController(replaced);

        // Act
        await using var reconnected = await second.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache }).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveInterviewStage.ProtocolInfo, reconnected.Nodes[20].InterviewStage);
        Assert.Empty(reconnected.Nodes[20].Endpoints[0].CapabilityReports);
        Assert.Null(reconnected.Nodes[20].DeviceDescription);
    }

    [Fact]
    public async Task WhenACachedCapabilityReportIsNotAKnownCommand_ThenItsCommandClassIsInterviewedAgainWithoutTheNodeInformation()
    {
        // Arrange
        var cache = new MemoryNodeCache();
        await InterviewAsync(cache, SimulatedNodes.BinarySwitch(20));
        cache.Replace(snapshot => WithCapabilityReports(snapshot, 20, reports => [.. reports.Select(report => report.StartsWith("72", StringComparison.Ordinal) ? "7205" : report)]));
        var second = new SimulatedController(SimulatedNodes.BinarySwitch(20));

        // Act
        await using var reconnected = await second.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache }).WaitAsync(TestTimeouts.Default);
        var stageAtConnect = reconnected.Nodes[20].InterviewStage;
        var manufacturerIdAtConnect = reconnected.Nodes[20].ManufacturerId;
        reconnected.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => reconnected.Nodes[20].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        Assert.Equal(ZWaveInterviewStage.NodeInfo, stageAtConnect);
        Assert.Null(manufacturerIdAtConnect);
        Assert.Equal((ushort)0x0086, reconnected.Nodes[20].ManufacturerId);
        Assert.Equal("ZW090", reconnected.Nodes[20].DeviceDescription?.Label);
        Assert.Single(second.Nodes[20].Received, item => item.Command is ManufacturerSpecificGet);
        Assert.DoesNotContain(second.Nodes[20].Received, item => item.Command is VersionCommandClassGet);
        Assert.DoesNotContain(second.Stick.ReceivedDataFrames, frame => frame.Function == FunctionId.RequestNodeInfo);
    }

    [Fact]
    public async Task WhenACachedNodeIsBroken_ThenItIsInterviewedAgainAndTheOtherNodesAreRestored()
    {
        // Arrange
        var cache = new MemoryNodeCache();
        await InterviewAsync(cache, SimulatedNodes.BinarySwitch(20), SimulatedNodes.MultiChannelSwitch(22));
        cache.Replace(snapshot => WithCapabilityReports(snapshot, 20, reports => [.. reports, "not hex"]));
        var second = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.MultiChannelSwitch(22));

        // Act
        await using var reconnected = await second.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache }).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveInterviewStage.ProtocolInfo, reconnected.Nodes[20].InterviewStage);
        Assert.Equal(ZWaveInterviewStage.Complete, reconnected.Nodes[22].InterviewStage);
        Assert.Equal(new byte[] { 0, 1, 2 }, reconnected.Nodes[22].Endpoints.Select(endpoint => endpoint.Index));
        Assert.Equal(0x10, reconnected.Nodes[22].Endpoints[1].GenericDeviceClass);
        Assert.True(reconnected.Nodes[22].Endpoints[2].Supports(ZWaveCommandClassId.SwitchBinary));
    }

    [Fact]
    public async Task WhenACommandClassWasRemovedByItsVersionAndTheRestoredNodeSendsItsNodeInformation_ThenTheCommandClassStaysRemoved()
    {
        // Arrange
        var cache = new MemoryNodeCache();
        await InterviewAsync(cache, CreateSwitchWithConfigurationInVersionZero(20));
        var second = new SimulatedController(CreateSwitchWithConfigurationInVersionZero(20));
        await using var reconnected = await second.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache }).WaitAsync(TestTimeouts.Default);
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        reconnected.Nodes[20].CommandReceived += (_, args) => { if (args.Received.Command is SwitchBinaryReport) received.TrySetResult(); };

        // Act
        second.Stick.SendFrame(FrameType.Request, FunctionId.ApplicationUpdate, [ApplicationUpdateType.NodeInfoReceived, 20, .. second.Nodes[20].NodeInformation]);
        second.SendCommand(20, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off });
        await received.Task.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(reconnected.Nodes[20].Endpoints[0].Supports(ZWaveCommandClassId.Configuration));
        Assert.True(reconnected.Nodes[20].Endpoints[0].Supports(ZWaveCommandClassId.SwitchBinary));
    }

    [Fact]
    public async Task WhenACachedListeningNodeIsDeadAtTheConnect_ThenItsValuesAreReadOnceItIsAlive()
    {
        // Arrange
        var cache = new MemoryNodeCache();
        await InterviewAsync(cache, SimulatedNodes.BinarySwitch(20));
        var node = SimulatedNodes.BinarySwitch(20);
        node.IsDead = true;
        var second = new SimulatedController(node);
        await using var reconnected = await second.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache }).WaitAsync(TestTimeouts.Default);
        reconnected.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => reconnected.Nodes[20].Status == ZWaveNodeStatus.Dead);

        // Act
        node.IsDead = false;
        second.SendCommand(20, new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off });
        await AsyncTestHelpers.WaitUntilAsync(() => node.Received.Any(item => item.Command is SwitchBinaryGet));

        // Assert
        Assert.Equal(ZWaveInterviewStage.Complete, reconnected.Nodes[20].InterviewStage);
        Assert.DoesNotContain(second.Stick.ReceivedDataFrames, frame => frame.Function == FunctionId.RequestNodeInfo);
    }

    [Fact]
    public async Task WhenTheCacheCannotBeLoaded_ThenTheNetworkIsInterviewedAndSavedAgain()
    {
        // Arrange
        var cache = new MemoryNodeCache { LoadFailure = new InvalidDataException("Broken.") };

        // Act
        await InterviewAsync(cache, SimulatedNodes.BinarySwitch(20));

        // Assert
        Assert.Equal(ZWaveInterviewStage.Complete, cache.Saved!.Nodes.Single(node => node.NodeId == 20).InterviewStage);
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    public async Task WhenTheCacheFailsToLoadForAnotherReasonThanBrokenData_ThenTheNetworkIsInterviewedAndTheCacheIsNotOverwritten(Type exceptionType)
    {
        // Arrange
        var logger = new RecordingLogger();
        var cache = new MemoryNodeCache { LoadFailure = (Exception)Activator.CreateInstance(exceptionType, "Locked.")! };
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));

        // Act
        await using (var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache }, new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default))
        {
            controller.StartInterview();
            await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage == ZWaveInterviewStage.Complete);
        }

        // Assert
        Assert.Equal(0, cache.SaveCount);
        Assert.Contains(logger.Warnings, message => message.Contains(exceptionType.Name, StringComparison.Ordinal) && message.Contains("not saved", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTheNetworkIsConnectedAndDisposed_ThenItIsSavedWithoutTheOwnNodeAndAlsoAtTheConnectIfANodeLeft(bool hasNodeLeft)
    {
        // Arrange
        var cache = new MemoryNodeCache();
        await InterviewAsync(cache, SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(23));
        var saveCount = cache.SaveCount;
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(23));
        simulator.SetNetworkNodes(hasNodeLeft ? [20] : [20, 23]);

        // Act
        var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache }).WaitAsync(TestTimeouts.Default);
        if (hasNodeLeft)
        {
            await AsyncTestHelpers.WaitUntilAsync(() => cache.SaveCount == saveCount + 1);
        }

        var savedAtConnect = cache.Saved!;
        await controller.DisposeAsync();

        // Assert
        Assert.Equal(saveCount + (hasNodeLeft ? 2 : 1), cache.SaveCount);
        Assert.All([savedAtConnect, cache.Saved], saved =>
        {
            Assert.Equal(hasNodeLeft ? [20] : [20, 23], saved!.Nodes.Select(node => (int)node.NodeId));
            Assert.All(saved.Nodes, node => Assert.Equal(ZWaveInterviewStage.Complete, node.InterviewStage));
            Assert.Equal(ZWaveNetworkSnapshot.CurrentFormatVersion, saved.FormatVersion);
        });
        Assert.False(cache.HasFailedCheck);
    }

    [Fact]
    public async Task WhenANodeIdWithAnOldEntryIsAssigned_ThenTheCacheIsSavedAtOnceWithoutItAndTheNodeIsInterviewedFromTheStart()
    {
        // Arrange: the save at the connect fails, so the old entry of node 24 is still stored.
        var cache = new MemoryNodeCache();
        await InterviewAsync(cache, SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(24));
        var saveCount = cache.SaveCount;
        cache.SaveFailure = new IOException("Disk full.");
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.BinarySwitch(24));
        simulator.SetNetworkNodes(20);
        await using var controller = await simulator.ConnectAsync(SimulatedOperations.Enabled with { NodeCache = cache }).WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => cache.SaveCount == saveCount + 1);
        cache.SaveFailure = null;
        var nodeIdsBefore = GetSavedNodeIds(cache);

        // Act
        var operation = await controller.StartAddNodeAsync(TimeSpan.FromMinutes(1), onNodeIdAssigned: null).WaitAsync(TestTimeouts.Default);
        simulator.Management.SendProgress(SimulatedNetworkManagement.NodeFound);
        simulator.Management.SendNodeId(24);
        await AsyncTestHelpers.WaitUntilAsync(() => cache.SaveCount == saveCount + 2);
        var nodeIdsOnceAssigned = GetSavedNodeIds(cache);
        simulator.AddNetworkNode(24);
        simulator.Management.SendProgress(SimulatedNetworkManagement.ProtocolDone);
        await operation.Completion.WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => GetSavedNodeIds(cache).SequenceEqual([20, 24]));

        // Assert
        Assert.Equal([20, 24], nodeIdsBefore);
        Assert.Equal([20], nodeIdsOnceAssigned);
        Assert.Single(simulator.Nodes[24].Received, item => item.Command is ManufacturerSpecificGet);
        Assert.DoesNotContain(simulator.Nodes[20].Received, item => item.Command is ManufacturerSpecificGet);
    }

    [Fact]
    public async Task WhenASaveIsSlow_ThenOnlyTheNewestSnapshotIsSavedAfterIt()
    {
        // Arrange
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cache = new MemoryNodeCache { FirstSaveGate = gate.Task };
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20), SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache }).WaitAsync(TestTimeouts.Default);
        controller.StartInterview();

        // The sleeping node is interviewed only once it wakes up, so its changes come while the save of the first node runs.
        await cache.FirstSaveStarted.WaitAsync(TestTimeouts.Default);

        // Act
        simulator.WakeUp(21);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].InterviewStage == ZWaveInterviewStage.Complete);
        gate.SetResult();
        await AsyncTestHelpers.WaitUntilAsync(() => cache.Saved?.Nodes.All(node => node.InterviewStage == ZWaveInterviewStage.Complete) == true);

        // Assert
        Assert.Equal(2, cache.SaveCount);
        Assert.False(cache.HasFailedCheck);
    }

    [Fact]
    public async Task WhenACachedFactChangesOutsideAStageChangeToComplete_ThenTheSaveWaitsUntilNoChangeCameForTwoSeconds()
    {
        // Arrange
        var cache = new MemoryNodeCache();
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache }).WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        simulator.WakeUp(21);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].InterviewStage == ZWaveInterviewStage.Complete && cache.SaveCount == 1);
        var delayTimers = simulator.Time.Timers.Count(timer => timer.DueTime == TimeSpan.FromSeconds(2));

        // Act
        simulator.SendCommand(21, new WakeUpIntervalReport { Seconds = 0, NodeId = SimulatedController.OwnNodeId });
        await simulator.Time.WaitForTimerAsync(TimeSpan.FromSeconds(2), delayTimers + 1);
        var saveCountBeforeTheDelay = cache.SaveCount;
        simulator.Time.Advance(TimeSpan.FromSeconds(2));
        await AsyncTestHelpers.WaitUntilAsync(() => cache.SaveCount == 2);

        // Assert
        Assert.Equal(1, saveCountBeforeTheDelay);
        Assert.Contains("840600000001", cache.Saved!.Nodes.Single().Endpoints[0].CapabilityReports);
    }

    [Fact]
    public async Task WhenSavingFails_ThenTheConnectionIsNotAffected()
    {
        // Arrange
        var cache = new MemoryNodeCache { SaveFailure = new IOException("Disk full.") };
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));

        // Act
        await using var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache }).WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage == ZWaveInterviewStage.Complete);
        await AsyncTestHelpers.WaitUntilAsync(() => cache.SaveCount > 0);

        // Assert
        Assert.False(controller.Completion.IsCompleted);
    }

    [Fact]
    public async Task WhenTheNodeInformationOverrodeTheDeviceClassesAndTheNetworkIsConnectedAgain_ThenTheNodeIsRestoredWithTheNodesDeviceClasses()
    {
        // Arrange
        var cache = new MemoryNodeCache();
        var first = new SimulatedController(CreateSwitchWithGenericClass0x11(20));
        first.ProtocolInfoOverrides[20] = SimulatedNodes.ListeningSwitchProtocolInfo;
        await using (var controller = await first.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache }).WaitAsync(TestTimeouts.Default))
        {
            controller.StartInterview();
            await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage == ZWaveInterviewStage.Complete);
        }

        var second = new SimulatedController(CreateSwitchWithGenericClass0x11(20));
        second.ProtocolInfoOverrides[20] = SimulatedNodes.ListeningSwitchProtocolInfo;

        // Act
        await using var reconnected = await second.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache }).WaitAsync(TestTimeouts.Default);

        // Assert
        var saved = cache.Saved!.Nodes.Single();
        Assert.Equal(0x10, saved.ProtocolInfo.GenericDeviceClass);
        Assert.Equal(0x11, saved.Endpoints[0].GenericDeviceClass);
        Assert.Equal(ZWaveInterviewStage.Complete, reconnected.Nodes[20].InterviewStage);
        Assert.Equal(0x11, reconnected.Nodes[20].ProtocolInfo.GenericDeviceClass);
        Assert.Equal(0x11, reconnected.Nodes[20].Endpoints[0].GenericDeviceClass);
    }

    [Fact]
    public async Task WhenTheCachedWakeUpDestinationIsAnotherNodeAndTheOptionIsOn_ThenTheCachedNodeGetsTheControllerAsDestinationAtItsWakeUp()
    {
        // Arrange
        var cache = new MemoryNodeCache();
        var first = new SimulatedController(SimulatedNodes.SleepingSensor(21).On<WakeUpIntervalGet>(_ => new WakeUpIntervalReport { Seconds = 1800, NodeId = 7 }));
        await using (var controller = await first.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache, SetWakeUpDestination = false }).WaitAsync(TestTimeouts.Default))
        {
            controller.StartInterview();
            first.WakeUp(21);
            await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].InterviewStage == ZWaveInterviewStage.Complete);
        }

        var node = SimulatedNodes.SleepingSensor(21).On<WakeUpIntervalGet>(_ => new WakeUpIntervalReport { Seconds = 1800, NodeId = 7 }).On<WakeUpIntervalSet>(_ => null);
        var second = new SimulatedController(node);

        // Act
        await using var reconnected = await second.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache }).WaitAsync(TestTimeouts.Default);
        var stageAtConnect = reconnected.Nodes[21].InterviewStage;
        reconnected.StartInterview();
        second.WakeUp(21);
        await AsyncTestHelpers.WaitUntilAsync(() => node.Received.Any(item => item.Command is BatteryGet));

        // Assert
        Assert.Equal(ZWaveInterviewStage.NodeInfo, stageAtConnect);
        Assert.Contains(node.Received, item => item.Command is WakeUpIntervalSet { NodeId: SimulatedController.OwnNodeId });
        Assert.DoesNotContain(node.Received, item => item.Command is ManufacturerSpecificGet or SensorMultilevelSupportedGetSensor);
        Assert.DoesNotContain(second.Stick.ReceivedDataFrames, frame => frame.Function == FunctionId.RequestNodeInfo);
    }

    [Fact]
    public async Task WhenTheCachedWakeUpDestinationIsAnotherNodeAndTheOptionIsOff_ThenTheCachedNodeStaysComplete()
    {
        // Arrange
        var cache = new MemoryNodeCache();
        await InterviewAsync(cache, new ZWaveControllerOptions { SetWakeUpDestination = false }, SimulatedNodes.SleepingSensor(21).On<WakeUpIntervalGet>(_ => new WakeUpIntervalReport { Seconds = 1800, NodeId = 7 }));
        var second = new SimulatedController(SimulatedNodes.SleepingSensor(21));

        // Act
        await using var reconnected = await second.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache, SetWakeUpDestination = false }).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveInterviewStage.Complete, reconnected.Nodes[21].InterviewStage);
    }

    [Fact]
    public async Task WhenTheCachedLifelineMissesTheControllerAndTheOptionIsOn_ThenTheCachedNodeGetsTheControllerInItsLifeline()
    {
        // Arrange
        var cache = new MemoryNodeCache();
        await InterviewAsync(cache, new ZWaveControllerOptions { ConfigureLifeline = false }, SimulatedNodes.ZWavePlusSwitchWithLifeline(20, 5, 7));
        var node = SimulatedNodes.ZWavePlusSwitchWithLifeline(20, 5, 7);
        var second = new SimulatedController(node);

        // Act
        await using var reconnected = await second.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache }).WaitAsync(TestTimeouts.Default);
        var stageAtConnect = reconnected.Nodes[20].InterviewStage;
        var isControllerInLifelineAtConnect = reconnected.Nodes[20].IsControllerInLifeline;
        reconnected.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => reconnected.Nodes[20].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        Assert.Equal(ZWaveInterviewStage.NodeInfo, stageAtConnect);
        Assert.False(isControllerInLifelineAtConnect);
        Assert.True(reconnected.Nodes[20].IsControllerInLifeline);
        Assert.Contains(node.Received, item => item.Command is AssociationSet { GroupingIdentifier: 1 });
        Assert.Equal(new byte[] { 7, SimulatedController.OwnNodeId }, reconnected.Nodes[20].Endpoints[0].GetCapabilityReport<AssociationReport>()!.NodeId.ToArray());
        Assert.DoesNotContain(node.Received, item => item.Command is ManufacturerSpecificGet or VersionCommandClassGet);
        Assert.DoesNotContain(second.Stick.ReceivedDataFrames, frame => frame.Function == FunctionId.RequestNodeInfo);
    }

    [Fact]
    public async Task WhenTheCachedLifelineHoldsTheController_ThenTheRestoredNodeHasTheControllerInItsLifelineAtTheConnect()
    {
        // Arrange
        var cache = new MemoryNodeCache();
        await InterviewAsync(cache, SimulatedNodes.ZWavePlusSwitchWithLifeline(20, 5, SimulatedController.OwnNodeId));
        var second = new SimulatedController(SimulatedNodes.ZWavePlusSwitchWithLifeline(20, 5, SimulatedController.OwnNodeId));

        // Act
        await using var reconnected = await second.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache }).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveInterviewStage.Complete, reconnected.Nodes[20].InterviewStage);
        Assert.True(reconnected.Nodes[20].IsControllerInLifeline);
    }

    [Fact]
    public async Task WhenTheCachedLifelineMissesTheControllerAndTheOptionIsOff_ThenTheCachedNodeStaysComplete()
    {
        // Arrange
        var cache = new MemoryNodeCache();
        await InterviewAsync(cache, new ZWaveControllerOptions { ConfigureLifeline = false }, SimulatedNodes.ZWavePlusSwitchWithLifeline(20, 5, 7));
        var second = new SimulatedController(SimulatedNodes.ZWavePlusSwitchWithLifeline(20, 5, 7));

        // Act
        await using var reconnected = await second.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache, ConfigureLifeline = false }).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveInterviewStage.Complete, reconnected.Nodes[20].InterviewStage);
        Assert.False(reconnected.Nodes[20].IsControllerInLifeline);
    }

    [Fact]
    public async Task WhenTheCachedLifelineOfAnInactiveNodeMissesTheController_ThenTheCachedNodeStaysComplete()
    {
        // Arrange
        var cache = new MemoryNodeCache();
        await InterviewAsync(cache, new ZWaveControllerOptions { ConfigureLifeline = false }, SimulatedNodes.ZWavePlusSwitchWithLifeline(20, 5, 7));
        var second = new SimulatedController(SimulatedNodes.ZWavePlusSwitchWithLifeline(20, 5, 7));

        // Act
        await using var reconnected = await second.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache, ActiveNodeIds = new HashSet<byte>() }).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveInterviewStage.Complete, reconnected.Nodes[20].InterviewStage);
    }

    [Fact]
    public async Task WhenTheCachedLifelineIsFull_ThenTheCachedNodeStaysComplete()
    {
        // Arrange
        var cache = new MemoryNodeCache();
        await InterviewAsync(cache, SimulatedNodes.ZWavePlusSwitchWithLifeline(20, 2, 7, 8));
        var second = new SimulatedController(SimulatedNodes.ZWavePlusSwitchWithLifeline(20, 2, 7, 8));

        // Act
        await using var reconnected = await second.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache }).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveInterviewStage.Complete, reconnected.Nodes[20].InterviewStage);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task WhenTheCachedLifelineOfAMultiChannelNodeNeedsAnEndpointAssociationItsVersionCannotSet_ThenTheRestoredNodeStaysCompleteAndNothingIsSet(byte multiChannelAssociationVersion)
    {
        // Arrange
        var cache = new MemoryNodeCache();
        await InterviewAsync(cache, SimulatedNodes.ZWavePlusMultiChannelSwitchWithLifeline(20, multiChannelAssociationVersion, maxNodes: 5, 7));
        var node = SimulatedNodes.ZWavePlusMultiChannelSwitchWithLifeline(20, multiChannelAssociationVersion, maxNodes: 5, 7);
        var second = new SimulatedController(node);

        // Act
        await using var reconnected = await second.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache }).WaitAsync(TestTimeouts.Default);
        var stageAtConnect = reconnected.Nodes[20].InterviewStage;
        reconnected.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => reconnected.Nodes[20].State.IsDynamicRefreshDone);

        // Assert
        Assert.Equal(ZWaveInterviewStage.Complete, stageAtConnect);
        Assert.False(reconnected.Nodes[20].IsControllerInLifeline);
        Assert.DoesNotContain(node.Received, item => item.Command is AssociationGet or AssociationSet or MultiChannelAssociationGet or MultiChannelAssociationSet);
    }

    [Fact]
    public async Task WhenTheStaticPartOfACommandClassChangedSinceTheCacheWasWritten_ThenOnlyThatCommandClassIsInterviewedAgain()
    {
        // Arrange
        var cache = new MemoryNodeCache();
        await InterviewAsync(cache, SimulatedNodes.BinarySwitch(20));
        cache.Replace(snapshot => WithRootCommandClasses(snapshot, 20, commandClass => commandClass.Id == ZWaveCommandClassId.ManufacturerSpecific ? commandClass with { InterviewRevision = 0 } : commandClass));
        var second = new SimulatedController(SimulatedNodes.BinarySwitch(20));

        // Act
        await using var reconnected = await second.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache }).WaitAsync(TestTimeouts.Default);
        var stageAtConnect = reconnected.Nodes[20].InterviewStage;
        reconnected.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => reconnected.Nodes[20].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        Assert.Equal(ZWaveInterviewStage.NodeInfo, stageAtConnect);
        Assert.Single(second.Nodes[20].Received, item => item.Command is ManufacturerSpecificGet);
        Assert.DoesNotContain(second.Nodes[20].Received, item => item.Command is VersionCommandClassGet);
        Assert.DoesNotContain(second.Stick.ReceivedDataFrames, frame => frame.Function == FunctionId.RequestNodeInfo);
    }

    [Fact]
    public async Task WhenACachedThermostatIsConnectedAgain_ThenItsSetpointsAreReadWithoutAskingForItsSetpointTypesAgain()
    {
        // Arrange
        var cache = new MemoryNodeCache();
        await InterviewAsync(cache, CreateThermostat(20));
        var thermostat = CreateThermostat(20);
        var second = new SimulatedController(thermostat);

        // Act
        await using var reconnected = await second.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache }).WaitAsync(TestTimeouts.Default);
        reconnected.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => reconnected.Nodes[20].State.IsDynamicRefreshDone);

        // Assert
        Assert.DoesNotContain(thermostat.Received, item => item.Command is ThermostatSetpointSupportedGet);
        Assert.Equal(
            [ThermostatSetpointSetpointType.Heating1, ThermostatSetpointSetpointType.Cooling1],
            thermostat.Received.Select(item => item.Command).OfType<ThermostatSetpointGet>().Select(get => get.SetpointType));
    }

    [Fact]
    public async Task WhenTheCacheLacksTheSupportedReportOfThermostatSetpoint_ThenTheNodeStaysCompleteAndOnlyTheFirstRefreshReadsItBeforeTheSetpointsAndSavesIt()
    {
        // Arrange
        var cache = new MemoryNodeCache();
        await InterviewAsync(cache, CreateThermostat(20));
        cache.Replace(snapshot => WithoutThermostatSetpointSupportedReport(snapshot, 20));
        var thermostat = CreateThermostat(20);
        var second = new SimulatedController(thermostat);
        await using var reconnected = await second.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache }).WaitAsync(TestTimeouts.Default);
        var stageAtConnect = reconnected.Nodes[20].InterviewStage;
        var saveCount = cache.SaveCount;

        // Act
        reconnected.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => reconnected.Nodes[20].State.IsDynamicRefreshDone);
        await AsyncTestHelpers.WaitUntilAsync(() => second.Time.CountActiveTimers(TimeSpan.FromSeconds(2)) == 1);
        second.Time.Advance(TimeSpan.FromSeconds(2));
        await AsyncTestHelpers.WaitUntilAsync(() => cache.SaveCount == saveCount + 1);
        var receivedBeforeRefresh = thermostat.Received.Count;
        await reconnected.Nodes[20].RefreshValuesAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        var commands = thermostat.Received.Take(receivedBeforeRefresh).Select(item => item.Command).ToList();
        Assert.Equal(ZWaveInterviewStage.Complete, stageAtConnect);
        Assert.Equal(ZWaveInterviewStage.Complete, reconnected.Nodes[20].InterviewStage);
        Assert.Single(commands, command => command is ThermostatSetpointSupportedGet);
        Assert.True(commands.FindIndex(command => command is ThermostatSetpointSupportedGet) < commands.FindIndex(command => command is ThermostatSetpointGet));
        Assert.Equal(
            [ThermostatSetpointSetpointType.Heating1, ThermostatSetpointSetpointType.Cooling1],
            commands.OfType<ThermostatSetpointGet>().Select(get => get.SetpointType));
        Assert.Single(reconnected.Nodes[20].Endpoints[0].CapabilityReports.OfType<ThermostatSetpointSupportedReport>());
        Assert.Contains(cache.Saved!.Nodes.Single().Endpoints[0].CapabilityReports, report => report.StartsWith("4305", StringComparison.Ordinal));
        var refreshCommands = thermostat.Received.Skip(receivedBeforeRefresh).Select(item => item.Command).ToList();
        Assert.DoesNotContain(refreshCommands, command => command is ThermostatSetpointSupportedGet);
        Assert.Equal(
            [ThermostatSetpointSetpointType.Heating1, ThermostatSetpointSetpointType.Cooling1],
            refreshCommands.OfType<ThermostatSetpointGet>().Select(get => get.SetpointType));
    }

    [Fact]
    public async Task WhenTheCacheLacksTheSupportedReportAndAnotherStaticPartIsInterviewedAgain_ThenTheRefreshOfTheInterviewReadsItAndTheSetpoints()
    {
        // Arrange
        var cache = new MemoryNodeCache();
        await InterviewAsync(cache, CreateThermostat(20));
        cache.Replace(snapshot => WithRootCommandClasses(
            WithoutThermostatSetpointSupportedReport(snapshot, 20),
            20,
            commandClass => commandClass.Id == ZWaveCommandClassId.ManufacturerSpecific ? commandClass with { InterviewRevision = 0 } : commandClass));
        var thermostat = CreateThermostat(20);
        var second = new SimulatedController(thermostat);
        await using var reconnected = await second.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache }).WaitAsync(TestTimeouts.Default);

        // Act
        reconnected.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => reconnected.Nodes[20].State.IsDynamicRefreshDone);

        // Assert
        Assert.Contains(thermostat.Received, item => item.Command is ThermostatSetpointSupportedGet);
        Assert.Contains(thermostat.Received, item => item.Command is ThermostatSetpointGet);
    }

    [Fact]
    public async Task WhenTheNodeDoesNotAnswerTheMissingSupportedReport_ThenNothingIsStoredOrReadAndTheNextRefreshAsksAgain()
    {
        // Arrange
        var reportTimeout = new ZWaveControllerOptions().ReportTimeout;
        var cache = new MemoryNodeCache();
        await InterviewAsync(cache, CreateThermostat(20));
        cache.Replace(snapshot => WithoutThermostatSetpointSupportedReport(snapshot, 20));
        var thermostat = CreateThermostat(20).On<ThermostatSetpointSupportedGet>(_ => null);
        var second = new SimulatedController(thermostat);
        await using var reconnected = await second.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache }).WaitAsync(TestTimeouts.Default);
        reconnected.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => thermostat.Received.Any(item => item.Command is ThermostatSetpointSupportedGet) && second.Time.CountActiveTimers(reportTimeout) == 1);
        second.Time.Advance(reportTimeout);
        await AsyncTestHelpers.WaitUntilAsync(() => reconnected.Nodes[20].State.IsDynamicRefreshDone);

        // Act
        var refresh = reconnected.Nodes[20].RefreshValuesAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => thermostat.Received.Count(item => item.Command is ThermostatSetpointSupportedGet) == 2 && second.Time.CountActiveTimers(reportTimeout) == 1);
        second.Time.Advance(reportTimeout);
        await refresh.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.DoesNotContain(thermostat.Received, item => item.Command is ThermostatSetpointGet);
        Assert.Empty(reconnected.Nodes[20].Endpoints[0].CapabilityReports.OfType<ThermostatSetpointSupportedReport>());
        Assert.Equal(ZWaveInterviewStage.Complete, reconnected.Nodes[20].InterviewStage);
    }

    [Fact]
    public async Task WhenTheFinalSaveDoesNotCompleteWithinTheSaveTimeout_ThenDisposalCancelsItAndReturnsWithAWarning()
    {
        // Arrange
        var saveTimeout = TimeSpan.FromSeconds(7);
        var cache = new HangingNodeCache { HangsSave = true };
        var logger = new RecordingLogger();
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { NodeCache = cache, NodeCacheSaveTimeout = saveTimeout }, new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);

        // Act
        var disposal = controller.DisposeAsync().AsTask();
        await cache.SaveStarted.WaitAsync(TestTimeouts.Default);
        await simulator.Time.WaitForTimerAsync(saveTimeout);
        simulator.Time.Advance(saveTimeout);
        await disposal.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(cache.SaveToken.IsCancellationRequested);
        Assert.Contains(logger.Warnings, message => message.Contains("node cache", StringComparison.Ordinal) && message.Contains("7", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenTheCacheLoadIgnoresItsTokenAndTheConnectIsCanceled_ThenConnectAsyncThrowsAndClosesTheTransport()
    {
        // Arrange
        var cache = new HangingNodeCache { HangsLoad = true };
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        using var cancellation = new CancellationTokenSource();
        var connect = ZWaveController.ConnectAsync(simulator, new ZWaveControllerOptions { NodeCache = cache, TimeProvider = simulator.Time }, cancellationToken: cancellation.Token);
        await cache.LoadStarted.WaitAsync(TestTimeouts.Default);

        // Act
        await cancellation.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connect.WaitAsync(TestTimeouts.Default));
        Assert.False(simulator.Stick.HasOpenStream);
    }

    private static int[] GetSavedNodeIds(MemoryNodeCache cache) => cache.Saved!.Nodes.Select(node => (int)node.NodeId).ToArray();

    private static Task InterviewAsync(MemoryNodeCache cache, params SimulatedNode[] nodes) => InterviewAsync(cache, new ZWaveControllerOptions(), nodes);

    private static async Task InterviewAsync(MemoryNodeCache cache, ZWaveControllerOptions options, params SimulatedNode[] nodes)
    {
        var simulator = new SimulatedController(nodes);
        await using var controller = await simulator.ConnectAsync(options with { NodeCache = cache }).WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        foreach (var node in nodes)
        {
            if (!node.IsListening)
            {
                simulator.WakeUp(node.NodeId);
            }

            await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[node.NodeId].InterviewStage == ZWaveInterviewStage.Complete);
        }
    }

    // A thermostat with Thermostat Setpoint v3 that supports Heating 1 and Cooling 1.
    private static SimulatedNode CreateThermostat(byte nodeId)
        => SimulatedNodes.Thermostat(nodeId, 3, [0x06], ThermostatSetpointSetpointType.Heating1, ThermostatSetpointSetpointType.Cooling1);

    // A binary switch whose node information lists Configuration, which it reports in version 0.
    private static SimulatedNode CreateSwitchWithConfigurationInVersionZero(byte nodeId) =>
        new SimulatedNode(nodeId, SimulatedNodes.ListeningSwitchProtocolInfo, ZWaveCommandClassId.SwitchBinary, ZWaveCommandClassId.Configuration, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<SwitchBinaryGet>(_ => new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off })
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 0x0086, ProductTypeId = 0x0001, ProductId = 0x005A })
            .AnswersVersions(new() { [ZWaveCommandClassId.SwitchBinary] = 1, [ZWaveCommandClassId.ManufacturerSpecific] = 2, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 2));

    // A binary switch whose node information says generic device class 0x11, where the preset's protocol info says 0x10.
    private static SimulatedNode CreateSwitchWithGenericClass0x11(byte nodeId) =>
        new SimulatedNode(nodeId, [0xD3, 0x9C, 0x01, 0x04, 0x11, 0x01], ZWaveCommandClassId.SwitchBinary, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<SwitchBinaryGet>(_ => new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off })
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 0x0086, ProductTypeId = 0x0001, ProductId = 0x005A })
            .AnswersVersions(new() { [ZWaveCommandClassId.SwitchBinary] = 1, [ZWaveCommandClassId.ManufacturerSpecific] = 2, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 2));

    private static ZWaveNetworkSnapshot WithRootCommandClasses(ZWaveNetworkSnapshot snapshot, byte nodeId, Func<ZWaveCommandClassSnapshot, ZWaveCommandClassSnapshot> replace) =>
        snapshot with
        {
            Nodes = [.. snapshot.Nodes.Select(node => node.NodeId != nodeId ? node : node with
            {
                Endpoints = [.. node.Endpoints.Select(endpoint => endpoint.Index != 0 ? endpoint : endpoint with { CommandClasses = [.. endpoint.CommandClasses.Select(replace)] })]
            })]
        };

    // The cache of a thermostat interviewed before the supported report of Thermostat Setpoint was stored.
    private static ZWaveNetworkSnapshot WithoutThermostatSetpointSupportedReport(ZWaveNetworkSnapshot snapshot, byte nodeId) =>
        WithCapabilityReports(snapshot, nodeId, reports => [.. reports.Where(report => !report.StartsWith("4305", StringComparison.Ordinal))]);

    private static ZWaveNetworkSnapshot WithCapabilityReports(ZWaveNetworkSnapshot snapshot, byte nodeId, Func<IEnumerable<string>, ImmutableArray<string>> replace) =>
        snapshot with
        {
            Nodes = [.. snapshot.Nodes.Select(node => node.NodeId != nodeId ? node : node with
            {
                Endpoints = [.. node.Endpoints.Select(endpoint => endpoint.Index != 0 ? endpoint : endpoint with { CapabilityReports = replace(endpoint.CapabilityReports) })]
            })]
        };

    // Keeps the latest snapshot in memory and records whether a save started before the previous one completed.
    private sealed class MemoryNodeCache : IZWaveNodeCache
    {
        private readonly Lock _lock = new();
        private readonly TaskCompletionSource _firstSaveStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _saving;
        private volatile bool _hasFailedCheck;
        private ZWaveNetworkSnapshot? _saved;
        private int _saveCount;

        public ZWaveNetworkSnapshot? Saved
        {
            get { lock (_lock) { return _saved; } }
        }

        public int SaveCount
        {
            get { lock (_lock) { return _saveCount; } }
        }

        /// <summary>Whether a save overlapped another or had the wrong home ID.</summary>
        public bool HasFailedCheck => _hasFailedCheck;

        public Exception? LoadFailure { get; init; }

        public Exception? SaveFailure { get; set; }

        /// <summary>A task the first save waits for.</summary>
        public Task? FirstSaveGate { get; init; }

        /// <summary>Completes when the first save starts, before it waits for <see cref="FirstSaveGate"/>.</summary>
        public Task FirstSaveStarted => _firstSaveStarted.Task;

        public void Replace(Func<ZWaveNetworkSnapshot, ZWaveNetworkSnapshot> replace)
        {
            lock (_lock)
            {
                _saved = replace(_saved!);
            }
        }

        public ValueTask<ZWaveNetworkSnapshot?> LoadAsync(uint homeId, CancellationToken cancellationToken) =>
            LoadFailure is { } failure ? ValueTask.FromException<ZWaveNetworkSnapshot?>(failure) : ValueTask.FromResult(Saved);

        public async ValueTask SaveAsync(uint homeId, ZWaveNetworkSnapshot snapshot, CancellationToken cancellationToken)
        {
            // Recorded instead of asserted, as the controller logs a failed save instead of throwing.
            if (homeId != SimulatedController.HomeId || Interlocked.Exchange(ref _saving, 1) != 0)
            {
                _hasFailedCheck = true;
            }

            bool isFirst;
            lock (_lock)
            {
                isFirst = _saveCount == 0;
            }

            _firstSaveStarted.TrySetResult();
            if (isFirst && FirstSaveGate is not null)
            {
                await FirstSaveGate.ConfigureAwait(false);
            }

            lock (_lock)
            {
                _saveCount++;
                _saved = SaveFailure is null ? snapshot : _saved;
            }

            Interlocked.Exchange(ref _saving, 0);
            if (SaveFailure is not null)
            {
                throw SaveFailure;
            }
        }
    }

    // A cache whose load or save never completes and ignores its token, like a custom cache on a hung network share.
    private sealed class HangingNodeCache : IZWaveNodeCache
    {
        private readonly TaskCompletionSource _loadStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _saveStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _never = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool HangsLoad { get; init; }

        public bool HangsSave { get; init; }

        public Task LoadStarted => _loadStarted.Task;

        public Task SaveStarted => _saveStarted.Task;

        public CancellationToken SaveToken { get; private set; }

        public async ValueTask<ZWaveNetworkSnapshot?> LoadAsync(uint homeId, CancellationToken cancellationToken)
        {
            _loadStarted.TrySetResult();
            if (HangsLoad)
            {
                await _never.Task.ConfigureAwait(false);
            }

            return null;
        }

        public async ValueTask SaveAsync(uint homeId, ZWaveNetworkSnapshot snapshot, CancellationToken cancellationToken)
        {
            SaveToken = cancellationToken;
            _saveStarted.TrySetResult();
            if (HangsSave)
            {
                await _never.Task.ConfigureAwait(false);
            }
        }
    }
}
