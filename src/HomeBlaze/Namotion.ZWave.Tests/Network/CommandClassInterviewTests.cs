using System.Collections.Concurrent;
using Namotion.Interceptor.Testing;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Network;
using Namotion.ZWave.Tests.Testing;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Network;

public class CommandClassInterviewTests
{
    private static readonly TimeSpan SendToSleepDelay = TimeSpan.FromMilliseconds(250);

    [Fact]
    public async Task WhenASensorIsInterviewed_ThenItsSupportedTypesAndScalesAreCapabilitiesAndItsValuesAreReported()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var temperatures = new ConcurrentQueue<decimal?>();
        controller.CommandReceived += (_, args) => { if (args.Received.Command is SensorMultilevelReport report) temperatures.Enqueue(report.Value); };
        controller.StartInterview();

        // Act
        simulator.WakeUp(21);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].InterviewStage == ZWaveInterviewStage.Complete && !temperatures.IsEmpty);
        var endpoint = controller.Nodes[21].Endpoints[0];

        // Assert
        Assert.Equal(new[] { SensorMultilevelSensorType.Temperature }, endpoint.SensorMultilevel.SupportedSensors!.GetSupportedSensorTypes());
        Assert.Equal(new byte[] { 0 }, endpoint.SensorMultilevel.FindSupportedScales(SensorMultilevelSensorType.Temperature)!.GetSupportedScales());
        Assert.Equal(3600u, endpoint.WakeUp.Interval!.Seconds);
        Assert.Equal(300u, endpoint.WakeUp.IntervalCapabilities!.MinimumWakeUpIntervalSeconds);
        Assert.Equal(21.5m, temperatures.First());
        var get = Assert.IsType<SensorMultilevelGet>(Assert.Single(simulator.Nodes[21].Received, item => item.Command is SensorMultilevelGet).Command);
        Assert.Equal((SensorMultilevelSensorType.Temperature, (byte)0), (get.SensorType, get.Scale));
    }

    [Fact]
    public async Task WhenTheWakeUpDestinationIsAnotherNode_ThenTheInterviewSetsItToTheControllerWithTheCurrentInterval()
    {
        // Arrange
        var node = SimulatedNodes.SleepingSensor(21);
        uint interval = 1800;
        byte destination = 7;
        node.On<WakeUpIntervalGet>(_ => new WakeUpIntervalReport { Seconds = interval, NodeId = destination });
        node.On<WakeUpIntervalSet>(set =>
        {
            interval = set.Seconds;
            destination = set.NodeId;
            return null;
        });
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();

        // Act
        simulator.WakeUp(21);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        var set = Assert.IsType<WakeUpIntervalSet>(Assert.Single(node.Received, item => item.Command is WakeUpIntervalSet).Command);
        Assert.Equal(1800u, set.Seconds);
        Assert.Equal(SimulatedController.OwnNodeId, set.NodeId);
        Assert.Equal(SimulatedController.OwnNodeId, controller.Nodes[21].Endpoints[0].WakeUp.Interval!.NodeId);
    }

    [Fact]
    public async Task WhenTheCurrentWakeUpIntervalIsOutsideTheCapabilities_ThenTheSetClampsIt()
    {
        // Arrange
        var node = SimulatedNodes.SleepingSensor(21);
        node.On<WakeUpIntervalGet>(_ => new WakeUpIntervalReport { Seconds = 100, NodeId = 0 });
        node.On<WakeUpIntervalSet>(_ => null);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();

        // Act
        simulator.WakeUp(21);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        var set = Assert.IsType<WakeUpIntervalSet>(Assert.Single(node.Received, item => item.Command is WakeUpIntervalSet).Command);
        Assert.Equal(300u, set.Seconds);
    }

    [Fact]
    public async Task WhenSettingTheWakeUpDestinationIsDisabled_ThenTheInterviewSendsNoSet()
    {
        // Arrange
        var node = SimulatedNodes.SleepingSensor(21);
        node.On<WakeUpIntervalGet>(_ => new WakeUpIntervalReport { Seconds = 1800, NodeId = 7 });
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { SetWakeUpDestination = false }).WaitAsync(TestTimeouts.Default);
        controller.StartInterview();

        // Act
        simulator.WakeUp(21);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        Assert.DoesNotContain(node.Received, item => item.Command is WakeUpIntervalSet);
        Assert.Equal(7, controller.Nodes[21].Endpoints[0].WakeUp.Interval!.NodeId);
    }

    [Fact]
    public async Task WhenTheProductIsInTheDeviceDatabase_ThenTheNodeHasItsDescription()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));

        // Act
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        Assert.Equal("ZW090", controller.Nodes[20].DeviceDescription?.Label);
        Assert.Equal("ZW090", controller.Nodes[1].DeviceDescription?.Label);
        Assert.Equal((ushort)0x005A, controller.Nodes[1].ProductId);
    }

    [Fact]
    public async Task WhenTheProductIsNotInTheDeviceDatabase_ThenTheInterviewCompletesWithoutDescription()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20).On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 0xFFFE, ProductTypeId = 0xFFFE, ProductId = 0xFFFE });
        var simulator = new SimulatedController(node);

        // Act
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        Assert.Null(controller.Nodes[20].DeviceDescription);
    }

    [Fact]
    public async Task WhenTheWakeUpIntervalIsZero_ThenTheNodeIsNotSentBackToSleep()
    {
        // Arrange
        var logger = new RecordingLogger();
        var node = SimulatedNodes.SleepingSensor(21);
        node.On<WakeUpIntervalGet>(_ => new WakeUpIntervalReport { Seconds = 0, NodeId = SimulatedController.OwnNodeId });
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);
        controller.StartInterview();

        // Act
        simulator.WakeUp(21);
        await AsyncTestHelpers.WaitUntilAsync(() => logger.Entries.Any(entry => entry.Message == "Node 21 wakes up manually only, so it is not sent back to sleep."));

        // Assert
        Assert.Equal(ZWaveInterviewStage.Complete, controller.Nodes[21].InterviewStage);
        Assert.True(controller.Nodes[21].State.IsDynamicRefreshDone);
        Assert.Equal(ZWaveNodeStatus.Awake, controller.Nodes[21].Status);
        Assert.DoesNotContain(node.Received, item => item.Command is WakeUpNoMoreInformation);
        Assert.DoesNotContain(simulator.Time.Timers, timer => timer.DueTime == SendToSleepDelay);
    }

    [Fact]
    public async Task WhenAMeterIsInterviewed_ThenItsSupportedScalesAreCapabilitiesAndEachScaleIsRead()
    {
        // Arrange
        var node = new SimulatedNode(20, SimulatedNodes.ListeningSwitchProtocolInfo, ZWaveCommandClassId.Meter, ZWaveCommandClassId.Notification, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 1, ProductTypeId = 2, ProductId = 3 })
            .On<MeterSupportedGet>(_ => new MeterSupportedReport { MeterReset = true, MeterType = MeterType.ElectricMeter, RateType = 0, MST = false, ScaleSupported0 = 0b0000_0101 })
            .On<MeterGet>(get => new MeterReport { MeterType = MeterType.ElectricMeter, RateType = MeterReportRateType.Import, ScaleBit2 = false, ScaleBits10 = get.Scale!.Value, Precision = 0, MeterValue = new byte[] { 0x01 } })
            .On<NotificationSupportedGet>(_ => new NotificationSupportedReport { V1Alarm = false, BitMask = new byte[] { 0b0100_0000 } })
            .On<NotificationEventSupportedGet>(get => new NotificationEventSupportedReport { NotificationType = get.NotificationType, BitMask = new byte[] { 0b0001_0000 } })
            .On<NotificationGet>(get => new NotificationReport { V1AlarmType = 0, V1AlarmLevel = 0, NotificationStatus = NotificationStatus.On, NotificationType = get.NotificationType, Event = 0xFE })
            .AnswersVersions(new() { [ZWaveCommandClassId.Meter] = 3, [ZWaveCommandClassId.Notification] = 3, [ZWaveCommandClassId.ManufacturerSpecific] = 1, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 0));
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();

        // Act
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);
        var endpoint = controller.Nodes[20].Endpoints[0];

        // Assert
        Assert.Equal(new[] { 0, 2 }, endpoint.Meter.Supported!.GetSupportedScales());
        Assert.Equal(new[] { NotificationType.AccessControl }, endpoint.Notification.Supported!.GetSupportedNotificationTypes());
        Assert.Equal(new byte[] { 4 }, endpoint.Notification.FindSupportedEvents(NotificationType.AccessControl)!.GetSupportedEvents());
        Assert.Equal(
            new byte?[] { 0, 2 },
            node.Received.Select(item => item.Command).OfType<MeterGet>().Select(get => get.Scale));
    }

    [Fact]
    public async Task WhenANodeSupportsNotificationVersion2OrLater_ThenTheDynamicPartReadsTheStateOfEachSupportedTypeWithStateVariables()
    {
        // Arrange
        var node = new SimulatedNode(20, SimulatedNodes.ListeningSwitchProtocolInfo, ZWaveCommandClassId.Notification, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 1, ProductTypeId = 2, ProductId = 3 })
            // Water (5) and Access Control (6), then Emergency Alarm (10), which has stateless events only.
            .On<NotificationSupportedGet>(_ => new NotificationSupportedReport { V1Alarm = false, BitMask = new byte[] { 0b0110_0000, 0b0000_0100 } })
            .On<NotificationEventSupportedGet>(get => new NotificationEventSupportedReport { NotificationType = get.NotificationType, BitMask = new byte[] { 0b0000_0110 } })
            .On<NotificationGet>(get => new NotificationReport
            {
                V1AlarmType = 0,
                V1AlarmLevel = 0,
                NotificationStatus = NotificationStatus.On,
                NotificationType = get.NotificationType,
                // Access Control: the door is open (0x16); Water: no notification pending.
                Event = get.NotificationType == NotificationType.AccessControl ? (byte)0x16 : (byte)0xFE
            })
            .AnswersVersions(new() { [ZWaveCommandClassId.Notification] = 8, [ZWaveCommandClassId.ManufacturerSpecific] = 1, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 0));
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var reports = new ConcurrentQueue<NotificationReport>();
        controller.CommandReceived += (_, args) => { if (args.Received.Command is NotificationReport report) reports.Enqueue(report); };

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);

        // Assert
        var gets = node.Received.Select(item => item.Command).OfType<NotificationGet>().ToArray();
        Assert.Equal(new NotificationType?[] { NotificationType.Water, NotificationType.AccessControl }, gets.Select(get => get.NotificationType));
        Assert.All(gets, get => Assert.Equal((byte)0, get.Event));
        Assert.Equal("Door state", Assert.Single(reports, report => report.NotificationType == NotificationType.AccessControl).Variable?.Name);
    }

    [Fact]
    public async Task WhenANodeHasNotificationVersion1_ThenTheDynamicPartReadsNoNotification()
    {
        // Arrange
        var node = new SimulatedNode(20, SimulatedNodes.ListeningSwitchProtocolInfo, ZWaveCommandClassId.Notification, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 1, ProductTypeId = 2, ProductId = 3 })
            .AnswersVersions(new() { [ZWaveCommandClassId.Notification] = 1, [ZWaveCommandClassId.ManufacturerSpecific] = 1, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 0));
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);

        // Assert
        Assert.DoesNotContain(node.Received, item => item.Command is NotificationGet);
    }

    [Fact]
    public async Task WhenAStaticReportIsMissing_ThenTheCommandClassIsInterviewedWithoutIt()
    {
        // Arrange
        var node = SimulatedNodes.SleepingSensor(21);
        var simulator = new SimulatedController(node);
        var dropped = DroppedAnswer.Of<SensorMultilevelSupportedGetSensor>(simulator, node, _ => null);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        simulator.WakeUp(21);

        // Act
        await dropped.AdvancePastReportTimeoutAsync(simulator);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        Assert.Null(controller.Nodes[21].Endpoints[0].SensorMultilevel.SupportedSensors);
        Assert.DoesNotContain(node.Received, item => item.Command is SensorMultilevelSupportedGetScale);
    }

    [Fact]
    public async Task WhenTheControllerIsMissingFromTheLifelineOfAZWavePlusNode_ThenTheInterviewAddsItAndStoresTheGroupReadAgain()
    {
        // Arrange
        var logger = new RecordingLogger();
        var node = SimulatedNodes.ZWavePlusSwitchWithLifeline(20, maxNodes: 5, 7);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        var set = Assert.IsType<AssociationSet>(Assert.Single(node.Received, item => item.Command is AssociationSet).Command);
        Assert.Equal((byte)1, set.GroupingIdentifier);
        Assert.Equal(new[] { SimulatedController.OwnNodeId }, set.NodeId.ToArray());
        Assert.Equal(2, node.Received.Count(item => item.Command is AssociationGet { GroupingIdentifier: 1 }));
        Assert.DoesNotContain(node.Received, item => item.Command is AssociationRemove or MultiChannelAssociationSet or MultiChannelAssociationRemove);
        Assert.Equal(new byte[] { 7, SimulatedController.OwnNodeId }, controller.Nodes[20].Endpoints[0].GetCapabilityReport<AssociationReport>()!.NodeId.ToArray());
        Assert.True(controller.Nodes[20].IsControllerInLifeline);
        Assert.DoesNotContain(logger.Warnings, message => message.Contains("lifeline", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenConfiguringTheLifelineIsOff_ThenTheInterviewStoresTheReportAndWarnsWithoutChangingTheAssociations()
    {
        // Arrange
        var logger = new RecordingLogger();
        var node = SimulatedNodes.ZWavePlusSwitchWithLifeline(20, maxNodes: 5, 7);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { ConfigureLifeline = false }, new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        var report = controller.Nodes[20].Endpoints[0].GetCapabilityReport<AssociationReport>();
        Assert.Equal((byte?)1, report?.GroupingIdentifier);
        Assert.Single(node.Received, item => item.Command is AssociationGet { GroupingIdentifier: 1 });
        Assert.DoesNotContain(node.Received, item => item.Command is AssociationSet or AssociationRemove);
        Assert.False(controller.Nodes[20].IsControllerInLifeline);
        Assert.Contains(logger.Warnings, message => message.Contains("lifeline", StringComparison.Ordinal) && message.Contains("20", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenTheNodeIsNotZWavePlus_ThenItsGroup1IsNotChangedAndAWarningIsLogged()
    {
        // Arrange
        var logger = new RecordingLogger();
        var node = CreateSwitchWithAssociation(20).AnswersLifeline(5, 7);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        Assert.NotNull(controller.Nodes[20].Endpoints[0].GetCapabilityReport<AssociationReport>());
        Assert.DoesNotContain(node.Received, item => item.Command is AssociationSet or AssociationRemove);
        Assert.Contains(logger.Warnings, message => message.Contains("lifeline", StringComparison.Ordinal) && message.Contains("Z-Wave Plus", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenTheControllerIsInTheLifeline_ThenNothingIsSetAndNoWarningIsLogged()
    {
        // Arrange
        var logger = new RecordingLogger();
        var node = SimulatedNodes.ZWavePlusSwitchWithLifeline(20, maxNodes: 5, SimulatedController.OwnNodeId);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        Assert.NotNull(controller.Nodes[20].Endpoints[0].GetCapabilityReport<AssociationReport>());
        Assert.Single(node.Received, item => item.Command is AssociationGet);
        Assert.DoesNotContain(node.Received, item => item.Command is AssociationSet or AssociationRemove);
        Assert.True(controller.Nodes[20].IsControllerInLifeline);
        Assert.DoesNotContain(logger.Warnings, message => message.Contains("lifeline", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenTheLifelineIsFull_ThenNoMemberIsAddedOrRemovedAndAWarningIsLogged()
    {
        // Arrange
        var logger = new RecordingLogger();
        var node = SimulatedNodes.ZWavePlusSwitchWithLifeline(20, maxNodes: 2, 7, 8);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        Assert.DoesNotContain(node.Received, item => item.Command is AssociationSet or AssociationRemove);
        Assert.Equal(new byte[] { 7, 8 }, controller.Nodes[20].Endpoints[0].GetCapabilityReport<AssociationReport>()!.NodeId.ToArray());
        Assert.False(controller.Nodes[20].IsControllerInLifeline);
        Assert.Contains(logger.Warnings, message => message.Contains("lifeline", StringComparison.Ordinal) && message.Contains("full", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenTheNodeDoesNotKeepTheController_ThenAWarningIsLogged()
    {
        // Arrange
        var logger = new RecordingLogger();
        var node = SimulatedNodes.ZWavePlusSwitchWithLifeline(20, maxNodes: 5, 7).On<AssociationSet>(_ => null);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        Assert.Single(node.Received, item => item.Command is AssociationSet);
        Assert.Equal(new byte[] { 7 }, controller.Nodes[20].Endpoints[0].GetCapabilityReport<AssociationReport>()!.NodeId.ToArray());
        Assert.False(controller.Nodes[20].IsControllerInLifeline);
        Assert.Contains(logger.Warnings, message => message.Contains("lifeline", StringComparison.Ordinal) && message.Contains("20", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenTheEndpointsOfAMultiChannelNodeHaveNoAssociation_ThenTheControllerIsAddedAsEndpoint0WithMultiChannelAssociationSet()
    {
        // Arrange
        var logger = new RecordingLogger();
        var node = CreateZWavePlusMultiChannelSwitchWithLifeline(20, multiChannelAssociationVersion: 3, maxNodes: 5, 7);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        var set = Assert.IsType<MultiChannelAssociationSet>(Assert.Single(node.Received, item => item.Command is MultiChannelAssociationSet).Command);
        Assert.Equal(new byte[] { 1, 0x00, SimulatedController.OwnNodeId, 0 }, set.Payload.ToArray());
        Assert.DoesNotContain(node.Received, item => item.Command is AssociationSet or AssociationRemove or MultiChannelAssociationRemove);
        Assert.Equal(2, node.Received.Count(item => item.Command is MultiChannelAssociationGet { GroupingIdentifier: 1 }));
        Assert.Equal(new byte[] { 1, 5, 0, 7, 0x00, SimulatedController.OwnNodeId, 0 }, controller.Nodes[20].Endpoints[0].GetCapabilityReport<MultiChannelAssociationReport>()!.Payload.ToArray());
        Assert.True(controller.Nodes[20].IsControllerInLifeline);
        Assert.DoesNotContain(logger.Warnings, message => message.Contains("lifeline", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenAMultiChannelNodeNeedsAnEndpointAssociationButHasMultiChannelAssociationVersion2_ThenTheLifelineIsNotChangedAndAWarningIsLogged()
    {
        // Arrange
        var logger = new RecordingLogger();
        var node = CreateZWavePlusMultiChannelSwitchWithLifeline(20, multiChannelAssociationVersion: 2, maxNodes: 5, 7);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        Assert.DoesNotContain(node.Received, item => item.Command is AssociationSet or MultiChannelAssociationSet);
        Assert.Contains(logger.Warnings, message => message.Contains("lifeline", StringComparison.Ordinal) && message.Contains("20", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenANodeWithMultiChannelAssociationHasNoMultiChannel_ThenTheControllerIsAddedWithAssociationSetAndTheMultiChannelGroupIsReadAgain()
    {
        // Arrange
        var node = new SimulatedNode(20, SimulatedNodes.ListeningSwitchProtocolInfo, ZWaveCommandClassId.ZWavePlusInfo, ZWaveCommandClassId.SwitchBinary, ZWaveCommandClassId.Association, ZWaveCommandClassId.MultiChannelAssociation, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<SwitchBinaryGet>(_ => new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off })
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 0x0086, ProductTypeId = 0x0001, ProductId = 0x005A })
            .AnswersLifeline(5, 7)
            .AnswersVersions(new() { [ZWaveCommandClassId.ZWavePlusInfo] = 2, [ZWaveCommandClassId.SwitchBinary] = 1, [ZWaveCommandClassId.Association] = 2, [ZWaveCommandClassId.MultiChannelAssociation] = 3, [ZWaveCommandClassId.ManufacturerSpecific] = 2, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 2));
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        var set = Assert.IsType<AssociationSet>(Assert.Single(node.Received, item => item.Command is AssociationSet).Command);
        Assert.Equal(new[] { SimulatedController.OwnNodeId }, set.NodeId.ToArray());
        Assert.DoesNotContain(node.Received, item => item.Command is MultiChannelAssociationSet);
        Assert.Equal(2, node.Received.Count(item => item.Command is MultiChannelAssociationGet { GroupingIdentifier: 1 }));
        Assert.Equal(new byte[] { 1, 5, 0, 7, SimulatedController.OwnNodeId }, controller.Nodes[20].Endpoints[0].GetCapabilityReport<MultiChannelAssociationReport>()!.Payload.ToArray());
        Assert.True(controller.Nodes[20].IsControllerInLifeline);
    }

    [Fact]
    public async Task WhenTheNodeIsNotActive_ThenItsLifelineIsNotChanged()
    {
        // Arrange
        var inactive = SimulatedNodes.ZWavePlusSwitchWithLifeline(20, maxNodes: 5, 7);
        var simulator = new SimulatedController(inactive, SimulatedNodes.BinarySwitch(30));
        await using var controller = await simulator.ConnectAsync(new ZWaveControllerOptions { ActiveNodeIds = new HashSet<byte> { 30 } }).WaitAsync(TestTimeouts.Default);

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[30].State.IsDynamicRefreshDone);

        // Assert
        Assert.Empty(inactive.Received);
    }

    [Fact]
    public async Task WhenTheNodeSupportsMultiChannelAssociation_ThenItsGroupIsReadInsteadAndAnEndpointAssociationToTheControllerCounts()
    {
        // Arrange
        var logger = new RecordingLogger();
        var node = new SimulatedNode(20, SimulatedNodes.ListeningSwitchProtocolInfo, ZWaveCommandClassId.SwitchBinary, ZWaveCommandClassId.Association, ZWaveCommandClassId.MultiChannelAssociation, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<SwitchBinaryGet>(_ => new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off })
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 0x0086, ProductTypeId = 0x0001, ProductId = 0x005A })
            .On<AssociationGet>(get => new AssociationReport { GroupingIdentifier = get.GroupingIdentifier, MaxNodesSupported = 5, ReportsToFollow = 0, NodeId = Array.Empty<byte>() })
            // Group 1, 5 nodes at most, no report to follow, no node, the marker, then node 1 endpoint 0.
            .On<MultiChannelAssociationGet>(get => new MultiChannelAssociationReport { Payload = new byte[] { get.GroupingIdentifier, 5, 0, 0x00, SimulatedController.OwnNodeId, 0x00 } })
            .AnswersVersions(new() { [ZWaveCommandClassId.SwitchBinary] = 1, [ZWaveCommandClassId.Association] = 2, [ZWaveCommandClassId.MultiChannelAssociation] = 3, [ZWaveCommandClassId.ManufacturerSpecific] = 2, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 2));
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync(loggerFactory: new RecordingLoggerFactory(logger)).WaitAsync(TestTimeouts.Default);

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        Assert.Single(node.Received, item => item.Command is MultiChannelAssociationGet { GroupingIdentifier: 1 });
        Assert.DoesNotContain(node.Received, item => item.Command is AssociationGet);
        Assert.NotNull(controller.Nodes[20].Endpoints[0].GetCapabilityReport<MultiChannelAssociationReport>());
        Assert.True(controller.Nodes[20].IsControllerInLifeline);
        Assert.DoesNotContain(logger.Warnings, message => message.Contains("lifeline", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenTheInterviewDidNotReadTheLifelineYet_ThenWhetherTheControllerIsInItIsUnknown()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.ZWavePlusSwitchWithLifeline(20, maxNodes: 5, SimulatedController.OwnNodeId));

        // Act
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Null(controller.Nodes[20].IsControllerInLifeline);
        Assert.Null(controller.Nodes[SimulatedController.OwnNodeId].IsControllerInLifeline);
    }

    [Fact]
    public async Task WhenTheNodeHasNoAssociation_ThenWhetherTheControllerIsInItsLifelineStaysUnknownAfterTheInterview()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        Assert.Null(controller.Nodes[20].IsControllerInLifeline);
    }

    [Fact]
    public async Task WhenTheLifelineContinuesInReportsThatWereNotRead_ThenWhetherTheControllerIsInItIsUnknown()
    {
        // Arrange
        var node = CreateSwitchWithAssociation(20)
            .On<AssociationGet>(get => new AssociationReport { GroupingIdentifier = get.GroupingIdentifier, MaxNodesSupported = 10, ReportsToFollow = 1, NodeId = new byte[] { 7 } });
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].InterviewStage == ZWaveInterviewStage.Complete);

        // Assert
        Assert.NotNull(controller.Nodes[20].Endpoints[0].GetCapabilityReport<AssociationReport>());
        Assert.Null(controller.Nodes[20].IsControllerInLifeline);
    }

    [Fact]
    public async Task WhenAWakeUpIntervalReportArrivesAfterTheInterview_ThenTheRootsCapabilityReportFollowsIt()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        simulator.WakeUp(21);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].InterviewStage == ZWaveInterviewStage.Complete);
        var root = controller.Nodes[21].Endpoints[0];
        var seen = new TaskCompletionSource<uint?>(TaskCreationOptions.RunContinuationsAsynchronously);
        controller.CommandReceived += (_, args) => { if (args.Received.Command is WakeUpIntervalReport) seen.TrySetResult(root.WakeUp.Interval?.Seconds); };

        // Act
        simulator.SendCommand(21, new WakeUpIntervalReport { Seconds = 0, NodeId = SimulatedController.OwnNodeId });
        var secondsInHandler = await seen.Task.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(0u, secondsInHandler);
        Assert.True(controller.Nodes[21].State.HasManualWakeUpOnly);
        Assert.NotNull(root.WakeUp.IntervalCapabilities);
    }

    [Fact]
    public async Task WhenTheWakeUpIntervalIsSetAfterTheInterview_ThenTheRootsCapabilityReportHasTheNewValues()
    {
        // Arrange
        var node = SimulatedNodes.SleepingSensor(21).On<WakeUpIntervalSet>(_ => null);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        controller.StartInterview();
        simulator.WakeUp(21);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].InterviewStage == ZWaveInterviewStage.Complete);
        simulator.WakeUp(21);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].Status == ZWaveNodeStatus.Awake);

        // Act
        await controller.Nodes[21].Endpoints[0].WakeUp.SetIntervalAsync(600, SimulatedController.OwnNodeId).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(600u, controller.Nodes[21].Endpoints[0].WakeUp.Interval?.Seconds);
    }

    [Fact]
    public async Task WhenASupportedSensorBitMaskListsEveryType_ThenOnlyDefinedTypesAreQueriedAndAtMostTheLimit()
    {
        // Arrange
        var node = SimulatedNodes.SleepingSensor(21)
            .On<SensorMultilevelSupportedGetSensor>(_ => new SensorMultilevelSupportedSensorReport { BitMask = Enumerable.Repeat((byte)0xFF, 40).ToArray() })
            .On<SensorMultilevelGet>(get => new SensorMultilevelReport { SensorType = get.SensorType ?? SensorMultilevelSensorType.Temperature, Scale = 0, Precision = 0, SensorValue = new byte[] { 20 } });
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        controller.StartInterview();
        simulator.WakeUp(21);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].State.IsDynamicRefreshDone);

        // Assert
        var scaleQueries = node.Received.Select(item => item.Command).OfType<SensorMultilevelSupportedGetScale>().Select(get => get.SensorType).ToArray();
        var valueQueries = node.Received.Select(item => item.Command).OfType<SensorMultilevelGet>().ToArray();
        Assert.Equal(TypeQueries.Maximum, scaleQueries.Length);
        Assert.Equal(scaleQueries.Length, scaleQueries.Distinct().Count());
        Assert.All(scaleQueries, sensorType => Assert.True(Enum.IsDefined(sensorType)));
        Assert.Equal(TypeQueries.Maximum, valueQueries.Length);
    }

    [Fact]
    public async Task WhenAnActuatorHasBasicWithoutAnotherActuatorCommandClass_ThenTheDynamicPartReadsBasic()
    {
        // Arrange
        var node = CreateNodeWithBasic(20, SimulatedNodes.ListeningSwitchProtocolInfo);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var reports = new ConcurrentQueue<BasicReport>();
        controller.CommandReceived += (_, args) => { if (args.Received.Command is BasicReport report) reports.Enqueue(report); };

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);

        // Assert
        Assert.Single(node.Received, item => item.Command is BasicGet);
        Assert.Equal((byte)0x63, Assert.Single(reports).CurrentValue);
    }

    [Fact]
    public async Task WhenAnEndpointHasBasicAndAnotherActuatorCommandClass_ThenTheDynamicPartDoesNotReadBasic()
    {
        // Arrange
        var node = new SimulatedNode(20, SimulatedNodes.ListeningSwitchProtocolInfo, ZWaveCommandClassId.SwitchBinary, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<SwitchBinaryGet>(_ => new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off })
            .On<BasicGet>(_ => new BasicReport { CurrentValue = 0 })
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 1, ProductTypeId = 2, ProductId = 3 })
            .AnswersVersions(new() { [ZWaveCommandClassId.Basic] = 1, [ZWaveCommandClassId.SwitchBinary] = 1, [ZWaveCommandClassId.ManufacturerSpecific] = 1, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 0));
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);

        // Assert
        Assert.True(controller.Nodes[20].Endpoints[0].Supports(ZWaveCommandClassId.Basic));
        Assert.Single(node.Received, item => item.Command is SwitchBinaryGet);
        Assert.DoesNotContain(node.Received, item => item.Command is BasicGet);
    }

    [Theory]
    [InlineData(0x01, 0x01)] // Remote Controller, the whole generic class
    [InlineData(0x02, 0x07)] // Static Controller: Gateway
    [InlineData(0x07, 0x01)] // Notification Sensor
    [InlineData(0x0F, 0x01)] // Repeater Slave
    [InlineData(0x0F, 0x03)] // Repeater Slave: IR Repeater
    [InlineData(0x18, 0x01)] // Wall Controller: Basic Wall Controller
    [InlineData(0x21, 0x01)] // Multilevel Sensor: Routing Multilevel Sensor
    [InlineData(0x31, 0x01)] // Meter, the whole generic class
    [InlineData(0x40, 0x0B)] // Entry Control: Secure Keypad
    public async Task WhenTheDeviceClassMustNotSupportBasic_ThenTheDynamicPartDoesNotReadBasic(byte genericDeviceClass, byte specificDeviceClass)
    {
        // Arrange
        var node = CreateNodeWithBasic(20, [0xD3, 0x9C, 0x01, 0x04, genericDeviceClass, specificDeviceClass]);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);

        // Assert
        Assert.True(controller.Nodes[20].Endpoints[0].Supports(ZWaveCommandClassId.Basic));
        Assert.DoesNotContain(node.Received, item => item.Command is BasicGet);
    }

    [Theory]
    [InlineData(0x11, 0x01)] // Multilevel Switch
    [InlineData(0x20, 0x01)] // Binary Sensor, which zwave-js does not exclude
    [InlineData(0x21, 0x02)] // Multilevel Sensor of another specific class
    public async Task WhenTheDeviceClassMaySupportBasic_ThenTheDynamicPartReadsBasic(byte genericDeviceClass, byte specificDeviceClass)
    {
        // Arrange
        var node = CreateNodeWithBasic(20, [0xD3, 0x9C, 0x01, 0x04, genericDeviceClass, specificDeviceClass]);
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);

        // Assert
        Assert.Single(node.Received, item => item.Command is BasicGet);
    }

    [Fact]
    public async Task WhenAnEndpointHasBasicOnly_ThenTheDynamicPartReadsBasicOnThatEndpoint()
    {
        // Arrange
        var node = new SimulatedNode(20, SimulatedNodes.ListeningSwitchProtocolInfo, ZWaveCommandClassId.MultiChannel, ZWaveCommandClassId.SwitchBinary, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<MultiChannelEndPointGet>(_ => new MultiChannelEndPointReport { Identical = false, Dynamic = false, IndividualEndPoints = 1, AggregatedEndPoints = 0 })
            .On<MultiChannelCapabilityGet>(get => new MultiChannelCapabilityReport { EndPoint = get.EndPoint, Dynamic = false, GenericDeviceClass = 0x10, SpecificDeviceClass = 0x01, CommandClassList = new byte[] { (byte)ZWaveCommandClassId.Basic } })
            .On<SwitchBinaryGet>(_ => new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off })
            .On<BasicGet>(_ => new BasicReport { CurrentValue = 0xFF }, endpoint: 1)
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 1, ProductTypeId = 2, ProductId = 3 })
            .AnswersVersions(new() { [ZWaveCommandClassId.MultiChannel] = 4, [ZWaveCommandClassId.Basic] = 1, [ZWaveCommandClassId.SwitchBinary] = 1, [ZWaveCommandClassId.ManufacturerSpecific] = 1, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 0));
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        controller.StartInterview();
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[20].State.IsDynamicRefreshDone);

        // Assert
        Assert.Equal(new byte[] { 1 }, node.Received.Where(item => item.Command is BasicGet).Select(item => item.Endpoint));
    }

    // An actuator that controls its state through Basic only: Basic v1 (99), Manufacturer Specific v1, Version v2.
    private static SimulatedNode CreateNodeWithBasic(byte nodeId, byte[] protocolInfo) =>
        new SimulatedNode(nodeId, protocolInfo, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<BasicGet>(_ => new BasicReport { CurrentValue = 0x63 })
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 1, ProductTypeId = 2, ProductId = 3 })
            .AnswersVersions(new() { [ZWaveCommandClassId.Basic] = 1, [ZWaveCommandClassId.ManufacturerSpecific] = 1, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 0));

    // A Z-Wave Plus double switch: Multi Channel v4 with two endpoints that have Binary Switch only, on a root with
    // Association v2, Multi Channel Association and the lifeline of AnswersLifeline.
    private static SimulatedNode CreateZWavePlusMultiChannelSwitchWithLifeline(byte nodeId, byte multiChannelAssociationVersion, byte maxNodes, params byte[] lifeline)
    {
        var node = new SimulatedNode(nodeId, SimulatedNodes.ListeningSwitchProtocolInfo, ZWaveCommandClassId.ZWavePlusInfo, ZWaveCommandClassId.MultiChannel, ZWaveCommandClassId.Association, ZWaveCommandClassId.MultiChannelAssociation, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<MultiChannelEndPointGet>(_ => new MultiChannelEndPointReport { Identical = false, Dynamic = false, IndividualEndPoints = 2, AggregatedEndPoints = 0 })
            .On<MultiChannelCapabilityGet>(get => new MultiChannelCapabilityReport { EndPoint = get.EndPoint, Dynamic = false, GenericDeviceClass = 0x10, SpecificDeviceClass = 0x01, CommandClassList = new byte[] { (byte)ZWaveCommandClassId.SwitchBinary } })
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 0x0086, ProductTypeId = 0x0003, ProductId = 0x0084 })
            .AnswersLifeline(maxNodes, lifeline)
            .AnswersVersions(new() { [ZWaveCommandClassId.ZWavePlusInfo] = 2, [ZWaveCommandClassId.MultiChannel] = 4, [ZWaveCommandClassId.Association] = 2, [ZWaveCommandClassId.MultiChannelAssociation] = multiChannelAssociationVersion, [ZWaveCommandClassId.ManufacturerSpecific] = 2, [ZWaveCommandClassId.Version] = 2, [ZWaveCommandClassId.SwitchBinary] = 1 }, firmware: (2, 1));
        foreach (var endpoint in new byte[] { 1, 2 })
        {
            node.On<SwitchBinaryGet>(_ => new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off }, endpoint);
        }

        return node;
    }

    // A binary switch with Association v2.
    private static SimulatedNode CreateSwitchWithAssociation(byte nodeId) =>
        new SimulatedNode(nodeId, SimulatedNodes.ListeningSwitchProtocolInfo, ZWaveCommandClassId.SwitchBinary, ZWaveCommandClassId.Association, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version)
            .On<SwitchBinaryGet>(_ => new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Off })
            .On<ManufacturerSpecificGet>(_ => new ManufacturerSpecificReport { ManufacturerId = 0x0086, ProductTypeId = 0x0001, ProductId = 0x005A })
            .AnswersVersions(new() { [ZWaveCommandClassId.SwitchBinary] = 1, [ZWaveCommandClassId.Association] = 2, [ZWaveCommandClassId.ManufacturerSpecific] = 2, [ZWaveCommandClassId.Version] = 2 }, firmware: (1, 2));
}
