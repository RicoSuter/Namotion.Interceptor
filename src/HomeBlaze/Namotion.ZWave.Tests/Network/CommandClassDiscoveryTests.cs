using Namotion.Interceptor.Testing;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.DeviceDatabase;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Network;

public class CommandClassDiscoveryTests
{
    [Fact]
    public async Task WhenANodeIsInterviewed_ThenItsIdentityFirmwareAndCommandClassVersionsAreKnown()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));

        // Act
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage >= ZWaveInterviewStage.CommandClasses);
        var node = controller.Nodes[20];

        // Assert
        Assert.Equal((ushort)0x0086, node.ManufacturerId);
        Assert.Equal((ushort)0x0001, node.ProductType);
        Assert.Equal((ushort)0x005A, node.ProductId);
        Assert.Equal(new ZWaveVersion(1, 2), node.FirmwareVersion);
        Assert.Equal(1, node.Endpoints[0].SupportedCommandClasses[ZWaveCommandClassId.SwitchBinary]);
        Assert.Equal(2, node.Endpoints[0].SupportedCommandClasses[ZWaveCommandClassId.ManufacturerSpecific]);
        Assert.Equal(2, node.Endpoints[0].SupportedCommandClasses[ZWaveCommandClassId.Version]);
        Assert.False(node.Endpoints[0].Supports(ZWaveCommandClassId.Basic));
        Assert.Equal(0x10, node.Endpoints[0].GenericDeviceClass);
        Assert.Equal(0x01, node.Endpoints[0].SpecificDeviceClass);
    }

    [Fact]
    public async Task WhenANodeIsInterviewed_ThenTheVersionOfVersionIsAskedFirstAndBasicBeforeTheOtherCommandClasses()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));

        // Act
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage >= ZWaveInterviewStage.CommandClasses);

        // Assert
        var queried = simulator.Nodes[20].Received
            .Select(item => item.Command)
            .Where(command => command is VersionGet or VersionCommandClassGet)
            .Select(command => command is VersionCommandClassGet get ? get.RequestedCommandClass.ToString() : nameof(VersionGet))
            .ToArray();
        Assert.Equal(new[] { "Version", nameof(VersionGet), "Basic", "SwitchBinary", "ManufacturerSpecific" }, queried);
    }

    [Fact]
    public async Task WhenANodeReportsVersionZeroForACommandClassOfItsNodeInformation_ThenTheCommandClassIsRemoved()
    {
        // Arrange
        var node = new SimulatedNode(20, SimulatedNodes.ListeningSwitchProtocolInfo, ZWaveCommandClassId.SwitchBinary, ZWaveCommandClassId.Meter, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 1, ProductTypeId = 2, ProductId = 3 })
            .AnswersVersions(new() { [ZWaveCommandClassId.SwitchBinary] = 1, [ZWaveCommandClassId.Version] = 1, [ZWaveCommandClassId.ManufacturerSpecific] = 1 }, firmware: (1, 0));
        var simulator = new SimulatedController(node);

        // Act
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage >= ZWaveInterviewStage.CommandClasses);

        // Assert
        Assert.False(controller.Nodes[20].Endpoints[0].Supports(ZWaveCommandClassId.Meter));
    }

    [Fact]
    public async Task WhenANodeInformationFrameListsACommandClassReportedInVersionZero_ThenItIsNotAddedAgain()
    {
        // Arrange
        var node = new SimulatedNode(20, SimulatedNodes.ListeningSwitchProtocolInfo, ZWaveCommandClassId.SwitchBinary, ZWaveCommandClassId.Meter, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 1, ProductTypeId = 2, ProductId = 3 })
            .On<SwitchBinaryGet>(_ => new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off })
            .AnswersVersions(new() { [ZWaveCommandClassId.SwitchBinary] = 1, [ZWaveCommandClassId.Version] = 1, [ZWaveCommandClassId.ManufacturerSpecific] = 1 }, firmware: (1, 0));
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        // The dynamic refresh is the last step, so no answer of the interview counts as the frame's activity.
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);
        var activity = controller.Nodes[20].State.ActivitySequence;

        // Act
        simulator.Stick.SendFrame(FrameType.Request, FunctionId.ApplicationUpdate, [ApplicationUpdateType.NodeInfoReceived, 20, .. node.NodeInformation]);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.ActivitySequence > activity);

        // Assert
        Assert.False(controller.Nodes[20].Endpoints[0].Supports(ZWaveCommandClassId.Meter));
        Assert.Equal(1, controller.Nodes[20].Endpoints[0].SupportedCommandClasses[ZWaveCommandClassId.SwitchBinary]);
    }

    [Fact]
    public async Task WhenANodeReportsVersionZeroForManufacturerSpecific_ThenItIsKeptInVersionOne()
    {
        // Arrange
        var node = new SimulatedNode(20, SimulatedNodes.ListeningSwitchProtocolInfo, ZWaveCommandClassId.SwitchBinary, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 1, ProductTypeId = 2, ProductId = 3 })
            .AnswersVersions(new() { [ZWaveCommandClassId.SwitchBinary] = 1, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 0));
        var simulator = new SimulatedController(node);

        // Act
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage >= ZWaveInterviewStage.CommandClasses);

        // Assert
        Assert.Equal(1, controller.Nodes[20].Endpoints[0].SupportedCommandClasses[ZWaveCommandClassId.ManufacturerSpecific]);
    }

    [Fact]
    public async Task WhenANodeReportsAVersionForBasic_ThenBasicIsSupported()
    {
        // Arrange
        var node = new SimulatedNode(20, SimulatedNodes.ListeningSwitchProtocolInfo, ZWaveCommandClassId.SwitchBinary, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 1, ProductTypeId = 2, ProductId = 3 })
            .AnswersVersions(new() { [ZWaveCommandClassId.Basic] = 2, [ZWaveCommandClassId.SwitchBinary] = 1, [ZWaveCommandClassId.ManufacturerSpecific] = 1, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 0));
        var simulator = new SimulatedController(node);

        // Act
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage >= ZWaveInterviewStage.CommandClasses);

        // Assert
        Assert.Equal(2, controller.Nodes[20].Endpoints[0].SupportedCommandClasses[ZWaveCommandClassId.Basic]);
    }

    [Fact]
    public async Task WhenAVersionReportIsMissing_ThenTheCommandClassIsVersionOne()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20);
        var simulator = new SimulatedController(node);
        var dropped = DroppedAnswer.Of<VersionCommandClassGet>(simulator, node, get => new VersionCommandClassReport
        {
            RequestedCommandClass = get.RequestedCommandClass,
            CommandClassVersion = get.RequestedCommandClass switch { ZWaveCommandClassId.SwitchBinary => 1, ZWaveCommandClassId.ManufacturerSpecific or ZWaveCommandClassId.Version => 2, _ => 0 }
        });

        // Act
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await dropped.AdvancePastReportTimeoutAsync(simulator);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage >= ZWaveInterviewStage.CommandClasses);

        // Assert
        Assert.Equal(1, controller.Nodes[20].Endpoints[0].SupportedCommandClasses[ZWaveCommandClassId.Version]);
        Assert.Equal(2, controller.Nodes[20].Endpoints[0].SupportedCommandClasses[ZWaveCommandClassId.ManufacturerSpecific]);
    }

    [Fact]
    public async Task WhenTheVersionReportIsMissing_ThenTheFirmwareVersionIsUnknownAndTheInterviewContinues()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20);
        var simulator = new SimulatedController(node);
        var dropped = DroppedAnswer.Of<VersionGet>(simulator, node, _ => null);

        // Act
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await dropped.AdvancePastReportTimeoutAsync(simulator);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage >= ZWaveInterviewStage.CommandClasses);

        // Assert
        Assert.Null(controller.Nodes[20].FirmwareVersion);
        Assert.Equal(1, controller.Nodes[20].Endpoints[0].SupportedCommandClasses[ZWaveCommandClassId.SwitchBinary]);
    }

    [Fact]
    public async Task WhenANodeHasNoVersionCommandClass_ThenEveryCommandClassIsVersionOne()
    {
        // Arrange
        var node = new SimulatedNode(20, SimulatedNodes.ListeningSwitchProtocolInfo, ZWaveCommandClassId.SwitchBinary, ZWaveCommandClassId.ManufacturerSpecific)
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 1, ProductTypeId = 2, ProductId = 3 });
        var simulator = new SimulatedController(node);

        // Act
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage >= ZWaveInterviewStage.CommandClasses);

        // Assert
        Assert.Equal(1, controller.Nodes[20].Endpoints[0].SupportedCommandClasses[ZWaveCommandClassId.SwitchBinary]);
        Assert.Equal(1, controller.Nodes[20].Endpoints[0].SupportedCommandClasses[ZWaveCommandClassId.ManufacturerSpecific]);
        Assert.DoesNotContain(simulator.Nodes[20].Received, item => item.Command is VersionCommandClassGet or VersionGet);
        Assert.Null(controller.Nodes[20].FirmwareVersion);
    }

    [Fact]
    public async Task WhenANodeHasNoManufacturerSpecificCommandClass_ThenItsIdentityIsUnknownAndTheInterviewContinues()
    {
        // Arrange
        var node = new SimulatedNode(20, SimulatedNodes.ListeningSwitchProtocolInfo, ZWaveCommandClassId.SwitchBinary);
        var simulator = new SimulatedController(node);

        // Act
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        Assert.Null(controller.Nodes[20].ManufacturerId);
        Assert.DoesNotContain(simulator.Nodes[20].Received, item => item.Command is ManufacturerSpecificGet);
    }

    [Fact]
    public async Task WhenAMultiChannelNodeIsInterviewed_ThenItsEndpointsHaveTheirCommandClassesAndAreAddressedThroughMultiChannel()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.MultiChannelSwitch(30));

        // Act
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        // The dynamic refresh is the last step, so none of its Gets comes after the Set.
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[30].State.IsDynamicRefreshDone);
        var node = controller.Nodes[30];
        await node.Endpoints[2].SwitchBinary.SetAsync(true).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new byte[] { 0, 1, 2 }, node.Endpoints.Select(endpoint => endpoint.Index));
        Assert.Equal(1, node.Endpoints[1].SupportedCommandClasses[ZWaveCommandClassId.SwitchBinary]);
        Assert.Equal(0x10, node.Endpoints[2].GenericDeviceClass);
        Assert.Equal(0x01, node.Endpoints[2].SpecificDeviceClass);
        Assert.Equal(2, simulator.Nodes[30].Received[^1].Endpoint);
        Assert.IsType<SwitchBinarySet>(simulator.Nodes[30].Received[^1].Command);
    }

    [Fact]
    public async Task WhenTheEndpointsOfANodeAreIdentical_ThenOnlyTheFirstCapabilityIsQueriedAndCopied()
    {
        // Arrange
        var node = SimulatedNodes.MultiChannelSwitch(30)
            .On<MultiChannelEndPointGet>(_ => new MultiChannelEndPointReport { Identical = true, Dynamic = false, IndividualEndPoints = 3, AggregatedEndPoints = 0 });
        var simulator = new SimulatedController(node);

        // Act
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[30].InterviewStage >= ZWaveInterviewStage.CommandClasses);

        // Assert
        var endpoints = controller.Nodes[30].Endpoints;
        Assert.Equal(new byte[] { 0, 1, 2, 3 }, endpoints.Select(endpoint => endpoint.Index));
        Assert.All(endpoints.Skip(1), endpoint => Assert.Equal(1, endpoint.SupportedCommandClasses[ZWaveCommandClassId.SwitchBinary]));
        Assert.All(endpoints.Skip(1), endpoint => Assert.Equal(0x10, endpoint.GenericDeviceClass));
        var capabilityGet = Assert.Single(simulator.Nodes[30].Received, item => item.Command is MultiChannelCapabilityGet);
        Assert.Equal(1, ((MultiChannelCapabilityGet)capabilityGet.Command).EndPoint);
    }

    [Fact]
    public async Task WhenAnEndpointHasACommandClassOfTheRoot_ThenItTakesTheRootsVersionWithoutAQuery()
    {
        // Arrange
        var node = new SimulatedNode(30, SimulatedNodes.ListeningSwitchProtocolInfo, ZWaveCommandClassId.SwitchBinary, ZWaveCommandClassId.MultiChannel, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 1, ProductTypeId = 2, ProductId = 3 })
            .On<MultiChannelEndPointGet>(_ => new MultiChannelEndPointReport { Identical = false, Dynamic = false, IndividualEndPoints = 1, AggregatedEndPoints = 0 })
            .On<MultiChannelCapabilityGet>(get => new MultiChannelCapabilityReport { EndPoint = get.EndPoint, Dynamic = false, GenericDeviceClass = 0x10, SpecificDeviceClass = 0x01, CommandClassList = new byte[] { (byte)ZWaveCommandClassId.SwitchBinary } })
            .AnswersVersions(new() { [ZWaveCommandClassId.SwitchBinary] = 2, [ZWaveCommandClassId.MultiChannel] = 3, [ZWaveCommandClassId.ManufacturerSpecific] = 1, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 0));
        var simulator = new SimulatedController(node);

        // Act
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[30].InterviewStage >= ZWaveInterviewStage.CommandClasses);

        // Assert
        Assert.Equal(2, controller.Nodes[30].Endpoints[1].SupportedCommandClasses[ZWaveCommandClassId.SwitchBinary]);
        Assert.Single(simulator.Nodes[30].Received, item => item.Command is VersionCommandClassGet { RequestedCommandClass: ZWaveCommandClassId.SwitchBinary });
    }

    [Fact]
    public async Task WhenANodeHasMultiChannelVersionOne_ThenItsEndpointsAreFoundWithMultiInstanceGet()
    {
        // Arrange
        var node = new SimulatedNode(30, SimulatedNodes.ListeningSwitchProtocolInfo, ZWaveCommandClassId.SwitchBinary, ZWaveCommandClassId.SensorMultilevel, ZWaveCommandClassId.MultiChannel, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 1, ProductTypeId = 2, ProductId = 3 })
            .On<MultiChannelMultiInstanceGet>(get => new MultiChannelMultiInstanceReport
            {
                CommandClassValue = get.CommandClassValue,
                Instances = get.CommandClassValue switch { ZWaveCommandClassId.SwitchBinary => 2, ZWaveCommandClassId.SensorMultilevel => 1, _ => 0 }
            })
            .AnswersVersions(new() { [ZWaveCommandClassId.SwitchBinary] = 1, [ZWaveCommandClassId.SensorMultilevel] = 5, [ZWaveCommandClassId.MultiChannel] = 1, [ZWaveCommandClassId.ManufacturerSpecific] = 1, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 0));
        node.On<SwitchBinarySet>(_ => null, endpoint: 2);
        foreach (var endpoint in new byte[] { 0, 1, 2 })
        {
            node.On<SwitchBinaryGet>(_ => new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off }, endpoint);
            node.On<SensorMultilevelSupportedGetSensor>(_ => new SensorMultilevelSupportedSensorReport { BitMask = new byte[] { 0x00 } }, endpoint);
            node.On<SensorMultilevelGet>(_ => new SensorMultilevelReport { SensorType = SensorMultilevelSensorType.Temperature, Scale = 0, Precision = 0, SensorValue = new byte[] { 20 } }, endpoint);
        }

        var simulator = new SimulatedController(node);

        // Act
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[30].State.IsDynamicRefreshDone);
        var endpoints = controller.Nodes[30].Endpoints;
        await endpoints[2].SwitchBinary.SetAsync(true).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new byte[] { 0, 1, 2 }, endpoints.Select(endpoint => endpoint.Index));
        Assert.Equal(new[] { ZWaveCommandClassId.SwitchBinary, ZWaveCommandClassId.SensorMultilevel }, endpoints[1].SupportedCommandClasses.Keys.Order());
        Assert.Equal(new[] { ZWaveCommandClassId.SwitchBinary }, endpoints[2].SupportedCommandClasses.Keys);
        Assert.Equal(5, endpoints[1].SupportedCommandClasses[ZWaveCommandClassId.SensorMultilevel]);
        Assert.Equal(0, endpoints[1].GenericDeviceClass);
        Assert.DoesNotContain(simulator.Nodes[30].Received, item => item.Command is MultiChannelEndPointGet);
        Assert.Equal(2, simulator.Nodes[30].Received[^1].Endpoint);
        Assert.IsType<SwitchBinarySet>(simulator.Nodes[30].Received[^1].Command);
    }

    [Fact]
    public async Task WhenANodeHasMultiChannelVersionOne_ThenOnlyItsApplicationCommandClassesAreAskedForInstances()
    {
        // Arrange
        var node = new SimulatedNode(30, SimulatedNodes.ListeningSwitchProtocolInfo, ZWaveCommandClassId.SwitchBinary, ZWaveCommandClassId.Configuration, ZWaveCommandClassId.Battery, ZWaveCommandClassId.CentralScene, ZWaveCommandClassId.MultiChannel, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 1, ProductTypeId = 2, ProductId = 3 })
            .On<MultiChannelMultiInstanceGet>(get => new MultiChannelMultiInstanceReport { CommandClassValue = get.CommandClassValue, Instances = 2 })
            .On<CentralSceneSupportedGet>(_ => new CentralSceneSupportedReport { Payload = new byte[] { 1 } })
            .AnswersVersions(new() { [ZWaveCommandClassId.SwitchBinary] = 1, [ZWaveCommandClassId.Configuration] = 1, [ZWaveCommandClassId.Battery] = 1, [ZWaveCommandClassId.CentralScene] = 1, [ZWaveCommandClassId.MultiChannel] = 1, [ZWaveCommandClassId.ManufacturerSpecific] = 1, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 0));
        var simulator = new SimulatedController(node);

        // Act
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[30].InterviewStage >= ZWaveInterviewStage.CommandClasses);

        // Assert
        var asked = simulator.Nodes[30].Received.Select(item => item.Command).OfType<MultiChannelMultiInstanceGet>().Select(get => get.CommandClassValue);
        Assert.Equal(new[] { ZWaveCommandClassId.SwitchBinary, ZWaveCommandClassId.Configuration }, asked);
        Assert.Equal(new[] { ZWaveCommandClassId.SwitchBinary, ZWaveCommandClassId.Configuration }, controller.Nodes[30].Endpoints[2].SupportedCommandClasses.Keys.Order());
    }

    [Fact]
    public async Task WhenTheManufacturerSpecificReportIsMissing_ThenTheAttemptFailsAndTheNextResumesAtTheCommandClassStage()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20);
        var simulator = new SimulatedController(node);
        var dropped = DroppedAnswer.Of<ManufacturerSpecificGet>(simulator, node, _ => new ManufacturerSpecificReport { ManufacturerId = 0x0086, ProductTypeId = 0x0001, ProductId = 0x005A });

        // Act
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await dropped.AdvancePastReportTimeoutAsync(simulator);
        await simulator.Time.WaitForTimerAsync(TimeSpan.FromSeconds(5));
        var stageAfterFailure = controller.Nodes[20].InterviewStage;
        simulator.Time.Advance(TimeSpan.FromSeconds(5));
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        Assert.Equal(ZWaveInterviewStage.NodeInfo, stageAfterFailure);
        Assert.Equal(1, simulator.Stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.RequestNodeInfo));
        Assert.Equal(2, simulator.Nodes[20].Received.Count(item => item.Command is ManufacturerSpecificGet));
    }

    [Fact]
    public async Task WhenTheManufacturerSpecificReportIsMissingInTheLastAttempt_ThenTheInterviewCompletesWithoutAnIdentity()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20);
        var simulator = new SimulatedController(node);
        var dropped = DroppedAnswer.Of<ManufacturerSpecificGet>(simulator, node, _ => new ManufacturerSpecificReport { ManufacturerId = 0x0086, ProductTypeId = 0x0001, ProductId = 0x005A });

        // Act
        await using var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { InterviewAttempts = 1 }).WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await dropped.AdvancePastReportTimeoutAsync(simulator);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        Assert.Null(controller.Nodes[20].ManufacturerId);
        Assert.Null(controller.Nodes[20].DeviceDescription);
        Assert.Single(simulator.Nodes[20].Received, item => item.Command is ManufacturerSpecificGet);
        Assert.NotNull(controller.Nodes[20].FirmwareVersion);
    }

    [Fact]
    public async Task WhenTheEndPointReportIsMissing_ThenTheNextAttemptResumesAtMultiChannelWithoutAskingForTheIdentityAndVersionsAgain()
    {
        // Arrange
        var node = SimulatedNodes.MultiChannelSwitch(30);
        var simulator = new SimulatedController(node);
        var dropped = DroppedAnswer.Of<MultiChannelEndPointGet>(simulator, node, _ => new MultiChannelEndPointReport { Identical = false, Dynamic = false, IndividualEndPoints = 2, AggregatedEndPoints = 0 });

        // Act
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await dropped.AdvancePastReportTimeoutAsync(simulator);
        await simulator.Time.WaitForTimerAsync(TimeSpan.FromSeconds(5));
        simulator.Time.Advance(TimeSpan.FromSeconds(5));
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[30].InterviewStage >= ZWaveInterviewStage.CommandClasses);

        // Assert
        var received = simulator.Nodes[30].Received;
        Assert.Single(received, item => item.Command is ManufacturerSpecificGet);
        Assert.Single(received, item => item.Command is VersionGet);
        Assert.Equal(2, received.Count(item => item.Command is MultiChannelEndPointGet));
        Assert.Equal(3, controller.Nodes[30].Endpoints.Length);
    }
}
