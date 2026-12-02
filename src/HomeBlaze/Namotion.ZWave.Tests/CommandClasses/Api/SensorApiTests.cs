using Namotion.Interceptor.Testing;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.CommandClasses.Api;

public class SensorApiTests
{
    private static async Task<ZWaveController> ConnectAwakeSensorAsync(SimulatedController simulator)
    {
        var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        simulator.WakeUp(21);
        await AsyncTestHelpers.WaitUntilAsync(() => controller.Nodes[21].Status == ZWaveNodeStatus.Awake);
        return controller;
    }

    private static SimulatedNode Meter(byte nodeId) =>
        SimulatedNodes.BinarySwitch(nodeId).On<MeterGet>(get => new MeterReport
        {
            MeterType = MeterType.ElectricMeter,
            RateType = MeterReportRateType.Import,
            ScaleBit2 = get.Scale is >= 4,
            ScaleBits10 = (byte)((get.Scale ?? 0) & 0x03),
            Precision = 0,
            MeterValue = new byte[] { 0x05 },
            DeltaTime = 0,
            Scale2 = get.Scale2
        });

    [Fact]
    public async Task WhenATemperatureIsRead_ThenTheValueAndUnitAreDecoded()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await ConnectAwakeSensorAsync(simulator);
        await ApiTestState.SetVersionAsync(controller, controller.Nodes[21].Endpoints[0], ZWaveCommandClassId.SensorMultilevel, 5);

        // Act
        var report = await controller.Nodes[21].Endpoints[0].SensorMultilevel.GetAsync(SensorMultilevelSensorType.Temperature, 0).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(21.5m, report.Value);
        Assert.Equal("°C", report.ScaleDefinition?.Unit);
    }

    [Fact]
    public async Task WhenAMultilevelSensorScaleIsGivenWithoutASensorType_ThenGetThrowsBeforeSending()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await ConnectAwakeSensorAsync(simulator);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(() => controller.Nodes[21].Endpoints[0].SensorMultilevel.GetAsync(scale: 1));
        Assert.Empty(simulator.Nodes[21].Received);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task WhenAMultilevelSensorTypeIsGivenBelowVersion5_ThenGetThrowsBeforeSending(byte version)
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await ConnectAwakeSensorAsync(simulator);
        var endpoint = controller.Nodes[21].Endpoints[0];
        await ApiTestState.SetVersionAsync(controller, endpoint, ZWaveCommandClassId.SensorMultilevel, version);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => endpoint.SensorMultilevel.GetAsync(SensorMultilevelSensorType.Temperature));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => endpoint.SensorMultilevel.GetAsync(SensorMultilevelSensorType.Temperature, 0));
        Assert.Empty(simulator.Nodes[21].Received);
    }

    [Fact]
    public async Task WhenTheSupportedScalesOfASensorTypeAreRead_ThenTheReportOfThatTypeIsReturned()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await ConnectAwakeSensorAsync(simulator);
        var endpoint = controller.Nodes[21].Endpoints[0];
        await ApiTestState.SetVersionAsync(controller, endpoint, ZWaveCommandClassId.SensorMultilevel, 5);

        // Act
        var report = await endpoint.SensorMultilevel.GetSupportedScalesAsync(SensorMultilevelSensorType.Temperature).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(SensorMultilevelSensorType.Temperature, report.SensorType);
        Assert.Equal(new byte[] { 0 }, report.GetSupportedScales());
    }

    [Fact]
    public async Task WhenTheSupportedSensorsAreRead_ThenTheSensorTypesAreReturned()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await ConnectAwakeSensorAsync(simulator);
        var endpoint = controller.Nodes[21].Endpoints[0];
        await ApiTestState.SetVersionAsync(controller, endpoint, ZWaveCommandClassId.SensorMultilevel, 5);

        // Act
        var report = await endpoint.SensorMultilevel.GetSupportedSensorsAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new[] { SensorMultilevelSensorType.Temperature }, report.GetSupportedSensorTypes());
    }

    [Fact]
    public async Task WhenTheBatteryIsRead_ThenTheLevelIsReturned()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await ConnectAwakeSensorAsync(simulator);

        // Act
        var report = await controller.Nodes[21].Endpoints[0].Battery.GetAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal((byte)87, report.Level);
    }

    [Fact]
    public async Task WhenAnExtendedMeterScaleIsRequestedFromVersion4_ThenScale2CarriesTheRest()
    {
        // Arrange
        var simulator = new SimulatedController(Meter(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var endpoint = controller.Nodes[20].Endpoints[0];
        await ApiTestState.SetVersionAsync(controller, endpoint, ZWaveCommandClassId.Meter, 6);

        // Act
        var report = await endpoint.Meter.GetAsync(scale: 8).WaitAsync(TestTimeouts.Default);

        // Assert
        var get = Assert.IsType<MeterGet>(simulator.Nodes[20].Received[0].Command);
        Assert.Equal((byte)7, get.Scale);
        Assert.Equal((byte)1, get.Scale2);
        Assert.Equal((MeterGetRateType)0, get.RateType);
        Assert.Equal(8, report.Scale);
    }

    [Fact]
    public async Task WhenAMeterScaleIsRequestedFromVersion3_ThenTheGetCarriesOnlyTheScale()
    {
        // Arrange
        var simulator = new SimulatedController(Meter(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var endpoint = controller.Nodes[20].Endpoints[0];
        await ApiTestState.SetVersionAsync(controller, endpoint, ZWaveCommandClassId.Meter, 3);

        // Act
        var report = await endpoint.Meter.GetAsync(scale: 5).WaitAsync(TestTimeouts.Default);

        // Assert
        var get = Assert.IsType<MeterGet>(simulator.Nodes[20].Received[0].Command);
        Assert.Equal((byte)5, get.Scale);
        Assert.Null(get.Scale2);
        Assert.Equal(5, report.Scale);
    }

    [Theory]
    [InlineData(2, 4)]
    [InlineData(3, 8)]
    [InlineData(6, 263)]
    [InlineData(6, -1)]
    public async Task WhenAMeterScaleCannotBeExpressedInTheVersion_ThenGetThrowsBeforeSending(byte version, int scale)
    {
        // Arrange
        var simulator = new SimulatedController(Meter(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var endpoint = controller.Nodes[20].Endpoints[0];
        await ApiTestState.SetVersionAsync(controller, endpoint, ZWaveCommandClassId.Meter, version);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => endpoint.Meter.GetAsync(scale));
        Assert.Empty(simulator.Nodes[20].Received);
    }

    [Fact]
    public async Task WhenTheMeterVersionIsReportedAs1_ThenTheGetIsEncodedWithoutAScale()
    {
        // Arrange
        var simulator = new SimulatedController(Meter(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var endpoint = controller.Nodes[20].Endpoints[0];
        await ApiTestState.SetVersionAsync(controller, endpoint, ZWaveCommandClassId.Meter, 1);

        // Act
        var report = await endpoint.Meter.GetAsync(scale: 0).WaitAsync(TestTimeouts.Default);

        // Assert
        var get = Assert.IsType<MeterGet>(simulator.Nodes[20].Received[0].Command);
        Assert.Null(get.Scale);
        Assert.Equal(5m, report.Value);
    }

    [Fact]
    public async Task WhenTheMeterVersionIsUnknown_ThenTheGetIsEncodedInTheLatestVersionWithTheScale()
    {
        // Arrange
        var simulator = new SimulatedController(Meter(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        var report = await controller.Nodes[20].Endpoints[0].Meter.GetAsync(scale: 0).WaitAsync(TestTimeouts.Default);

        // Assert
        var get = Assert.IsType<MeterGet>(simulator.Nodes[20].Received[0].Command);
        Assert.Equal((byte)0, get.Scale);
        Assert.Equal(5m, report.Value);
    }

    [Fact]
    public async Task WhenANotificationIsReadFromVersion3_ThenTheGetCarriesTheTypeAndEventAndTheReportOfThatTypeIsReturned()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20).On<NotificationGet>(get => new NotificationReport
        {
            V1AlarmType = 0, V1AlarmLevel = 0, NotificationStatus = NotificationStatus.On, NotificationType = get.NotificationType, Event = get.Event
        });
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var endpoint = controller.Nodes[20].Endpoints[0];
        await ApiTestState.SetVersionAsync(controller, endpoint, ZWaveCommandClassId.Notification, 3);

        // Act
        var report = await endpoint.Notification.GetAsync(NotificationType.HomeSecurity, 8).WaitAsync(TestTimeouts.Default);

        // Assert
        var get = Assert.IsType<NotificationGet>(simulator.Nodes[20].Received[0].Command);
        Assert.Equal(NotificationType.HomeSecurity, get.NotificationType);
        Assert.Equal((byte)8, get.Event);
        Assert.Equal(NotificationType.HomeSecurity, report.NotificationType);
    }

    [Fact]
    public async Task WhenANotificationTypeIsReadFromAReportedVersion1_ThenGetThrowsBeforeSending()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var endpoint = controller.Nodes[20].Endpoints[0];
        await ApiTestState.SetVersionAsync(controller, endpoint, ZWaveCommandClassId.Notification, 1);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => endpoint.Notification.GetAsync(NotificationType.HomeSecurity));
        Assert.Empty(simulator.Nodes[20].Received);
    }

    [Fact]
    public async Task WhenANotificationTypeIsReadWithAnUnknownVersion_ThenTheGetCarriesTheTypeAndEvent()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20).On<NotificationGet>(get => new NotificationReport
        {
            V1AlarmType = 0, V1AlarmLevel = 0, NotificationStatus = NotificationStatus.On, NotificationType = get.NotificationType, Event = get.Event
        });
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        var report = await controller.Nodes[20].Endpoints[0].Notification.GetAsync(NotificationType.HomeSecurity, 8).WaitAsync(TestTimeouts.Default);

        // Assert
        var get = Assert.IsType<NotificationGet>(simulator.Nodes[20].Received[0].Command);
        Assert.Equal(NotificationType.HomeSecurity, get.NotificationType);
        Assert.Equal((byte)8, get.Event);
        Assert.Equal(NotificationType.HomeSecurity, report.NotificationType);
    }

    [Fact]
    public async Task WhenAnAlarmIsRead_ThenTheReportOfThatAlarmTypeIsReturned()
    {
        // Arrange
        // The node answers with another alarm type first; the report of the requested type follows.
        var node = SimulatedNodes.BinarySwitch(20).On<NotificationGet>(_ => new NotificationReport { V1AlarmType = 4, V1AlarmLevel = 0x01 });
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        var get = controller.Nodes[20].Endpoints[0].Notification.GetAlarmAsync(9);
        await AsyncTestHelpers.WaitUntilAsync(() => node.Received.Count == 1);
        simulator.SendCommand(20, new NotificationReport { V1AlarmType = 9, V1AlarmLevel = 0xFF });
        var report = await get.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(9, Assert.IsType<NotificationGet>(simulator.Nodes[20].Received[0].Command).V1AlarmType);
        Assert.Equal(9, report.V1AlarmType);
        Assert.Equal(0xFF, report.V1AlarmLevel);
    }

    [Fact]
    public async Task WhenABinarySensorTypeIsRead_ThenAReportOfAnotherTypeIsIgnored()
    {
        // Arrange
        // The node answers with another sensor type first; the report of the requested type follows.
        var node = SimulatedNodes.BinarySwitch(20).On<SensorBinaryGet>(_ => new SensorBinaryReport { SensorValue = SensorBinarySensorValue.Idle, SensorType = 10 });
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var endpoint = controller.Nodes[20].Endpoints[0];
        await ApiTestState.SetVersionAsync(controller, endpoint, ZWaveCommandClassId.SensorBinary, 2);

        // Act
        var get = endpoint.SensorBinary.GetAsync(sensorType: 6);
        await AsyncTestHelpers.WaitUntilAsync(() => node.Received.Count == 1);
        simulator.SendCommand(20, new SensorBinaryReport { SensorValue = SensorBinarySensorValue.DetectedAnEvent, SensorType = 6 });
        var report = await get.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal((byte)6, Assert.IsType<SensorBinaryGet>(simulator.Nodes[20].Received[0].Command).SensorType);
        Assert.Equal((byte)6, report.SensorType);
        Assert.True(report.IsDetected);
    }

    [Fact]
    public async Task WhenABinarySensorTypeIsReadFromVersion1_ThenAReportWithoutATypeAnswersIt()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20).On<SensorBinaryGet>(_ => new SensorBinaryReport { SensorValue = SensorBinarySensorValue.Idle });
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var endpoint = controller.Nodes[20].Endpoints[0];
        await ApiTestState.SetVersionAsync(controller, endpoint, ZWaveCommandClassId.SensorBinary, 1);

        // Act
        var report = await endpoint.SensorBinary.GetAsync(sensorType: 6).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Null(Assert.IsType<SensorBinaryGet>(simulator.Nodes[20].Received[0].Command).SensorType);
        Assert.False(report.IsDetected);
    }

    [Fact]
    public async Task WhenASensorAlarmIsRead_ThenTheReportOfThatTypeIsReturned()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20).On<SensorAlarmGet>(get => new SensorAlarmReport { SourceNodeId = 20, SensorType = get.SensorType, SensorState = 0xFF, Seconds = 0 });
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        var report = await controller.Nodes[20].Endpoints[0].SensorAlarm.GetAsync(2).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(2, report.SensorType);
        Assert.True(report.IsAlarm);
    }

    [Fact]
    public async Task WhenTheSupportedScenesAreRead_ThenTheSceneCountIsReturned()
    {
        // Arrange
        var node = SimulatedNodes.BinarySwitch(20).On<CentralSceneSupportedGet>(_ => new CentralSceneSupportedReport { Payload = new byte[] { 0x03 } });
        var simulator = new SimulatedController(node);
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);

        // Act
        var report = await controller.Nodes[20].Endpoints[0].CentralScene.GetSupportedAsync().WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal((byte)3, report.SupportedScenes);
    }

    [Fact]
    public async Task WhenTheEndpointHasSensorCapabilityReports_ThenTheApisReturnThemByType()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.SleepingSensor(21));
        await using var controller = await simulator.ConnectAsync().WaitAsync(TestTimeouts.Default);
        var endpoint = controller.Nodes[21].Endpoints[0];
        var sensors = new SensorMultilevelSupportedSensorReport { BitMask = new byte[] { 0x21 } };
        var temperatureScales = new SensorMultilevelSupportedScaleReport { SensorType = SensorMultilevelSensorType.Temperature, ScaleBitMask = 0x01 };
        var humidityScales = new SensorMultilevelSupportedScaleReport { SensorType = SensorMultilevelSensorType.RelativeHumidity, ScaleBitMask = 0x01 };
        var notificationTypes = new NotificationSupportedReport { V1Alarm = false, BitMask = new byte[] { 0x80 } };
        var homeSecurityEvents = new NotificationEventSupportedReport { NotificationType = NotificationType.HomeSecurity, BitMask = new byte[] { 0x00, 0x01 } };
        var meter = new MeterSupportedReport { MeterType = MeterType.ElectricMeter, RateType = MeterSupportedReportRateType.ImportOnly, MeterReset = true, ScaleSupported0 = 0x05, MST = false };
        var scenes = new CentralSceneSupportedReport { Payload = new byte[] { 0x02 } };

        // Act
        await ApiTestState.SetCapabilityReportsAsync(controller, endpoint, sensors, temperatureScales, humidityScales, notificationTypes, homeSecurityEvents, meter, scenes);

        // Assert
        Assert.Same(sensors, endpoint.SensorMultilevel.SupportedSensors);
        Assert.Same(humidityScales, endpoint.SensorMultilevel.FindSupportedScales(SensorMultilevelSensorType.RelativeHumidity));
        Assert.Null(endpoint.SensorMultilevel.FindSupportedScales(SensorMultilevelSensorType.Luminance));
        Assert.Same(notificationTypes, endpoint.Notification.Supported);
        Assert.Same(homeSecurityEvents, endpoint.Notification.FindSupportedEvents(NotificationType.HomeSecurity));
        Assert.Null(endpoint.Notification.FindSupportedEvents(NotificationType.Smoke));
        Assert.Same(meter, endpoint.Meter.Supported);
        Assert.Same(scenes, endpoint.CentralScene.Supported);
        Assert.Null(endpoint.SensorBinary.Supported);
        Assert.Null(endpoint.SensorAlarm.Supported);
    }
}
