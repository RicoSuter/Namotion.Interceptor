using HomeBlaze.Abstractions.Inputs;
using HomeBlaze.Abstractions.Sensors;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.ZWave.Mapping;
using Namotion.Devices.ZWave.Tests.Testing;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.DeviceDatabase;

namespace Namotion.Devices.ZWave.Tests;

public class ZWaveDeviceTests
{
    private static readonly DateTimeOffset Timestamp = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);

    private static readonly ZWaveNodeFacts Plug = Facts.Node(
        Facts.Endpoint(0, 0x10, 0x01, (ZWaveCommandClassId.SwitchBinary, 1), (ZWaveCommandClassId.Battery, 1)));

    // Notification version 2, Sensor Alarm without its supported report and Binary Sensor version 1 have no supported
    // report, so their components come from reports.
    private static readonly ZWaveNodeFacts ReportDefinedNotifications = Facts.Node(
        Facts.Endpoint(0, 0x07, 0x01, (ZWaveCommandClassId.Notification, 2), (ZWaveCommandClassId.SensorAlarm, 1), (ZWaveCommandClassId.SensorBinary, 1)));

    [Fact]
    public void WhenACompleteNodeIsReconciled_ThenItsPlannedComponentsAreCreated()
    {
        // Arrange
        var device = TestDevices.CreateDevice();
        device.ApplyFacts(Plug);

        // Act
        device.ReconcileComponents();

        // Assert
        Assert.Equal(ZWaveCommandClassId.SwitchBinary, device.Switches[0].Source);
        Assert.NotNull(device.Battery);
    }

    [Fact]
    public void WhenAReportArrives_ThenTheComponentOfItsEndpointIsUpdated()
    {
        // Arrange
        var device = CreateReconciled(Plug);

        // Act
        device.ApplyCommand(Received(new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.On }), Timestamp);

        // Assert
        Assert.True(device.Switches[0].IsOn);
        Assert.Equal(Timestamp, device.LastUpdated);
    }

    [Fact]
    public void WhenAReportOfAReportDefinedCommandClassArrivesAfterComplete_ThenItsComponentIsCreated()
    {
        // Arrange
        var device = CreateReconciled(Facts.Node(Facts.Endpoint(0, 0x21, 0x01, (ZWaveCommandClassId.SensorMultilevel, 4))));

        // Act
        device.ApplyCommand(Received(new SensorMultilevelReport { SensorType = SensorMultilevelSensorType.Temperature, Scale = 1, Precision = 1, SensorValue = new byte[] { 0x02, 0xC3 } }), Timestamp);

        // Assert
        Assert.Equal(21.5m, device.TemperatureSensors[0].Temperature);
    }

    [Fact]
    public void WhenALuxReadingArrivesForASensorTypeWithoutASupportedScaleReport_ThenTheLightSensorIsCreated()
    {
        // Arrange
        var device = CreateReconciled(Facts.Node(Facts.Endpoint(0, 0x21, 0x01, (ZWaveCommandClassId.SensorMultilevel, 5)).WithReports(
            new SensorMultilevelSupportedSensorReport { BitMask = new byte[] { 0x04 } })));

        // Act
        device.ApplyCommand(Received(new SensorMultilevelReport { SensorType = SensorMultilevelSensorType.Luminance, Scale = 1, Precision = 0, SensorValue = new byte[] { 0x01, 0x2C } }), Timestamp);

        // Assert
        Assert.Equal(300m, device.LightSensors[0].Illuminance);
        Assert.Empty(device.Sensors);
    }

    [Fact]
    public void WhenAReportDefinedReportArrivesBeforeComplete_ThenNoComponentIsCreated()
    {
        // Arrange
        var device = TestDevices.CreateDevice();
        device.ApplyFacts(Facts.Node(Facts.Endpoint(0, 0x21, 0x01, (ZWaveCommandClassId.SensorMultilevel, 4))));

        // Act
        device.ApplyCommand(Received(new SensorMultilevelReport { SensorType = SensorMultilevelSensorType.Temperature, Scale = 0, Precision = 1, SensorValue = new byte[] { 0x00, 0xD7 } }), Timestamp);

        // Assert
        Assert.Empty(device.TemperatureSensors);
    }

    [Theory]
    [InlineData((sbyte)101)]
    [InlineData((sbyte)-1)]
    public void WhenAHumidityReadingIsOutsideZeroToHundredPercent_ThenItIsIgnored(sbyte percent)
    {
        // Arrange
        var device = CreateReconciled(Facts.Node(Facts.Endpoint(0, 0x21, 0x01, (ZWaveCommandClassId.SensorMultilevel, 4))));
        device.ApplyCommand(Received(Humidity(45)), Timestamp);

        // Act
        device.ApplyCommand(Received(Humidity(percent)), Timestamp.AddMinutes(1));

        // Assert
        Assert.Equal(0.45m, device.HumiditySensors[0].Humidity);
        Assert.Equal(Timestamp, device.HumiditySensors[0].LastUpdated);
    }

    [Fact]
    public void WhenTheFirstHumidityReadingIsOutOfRange_ThenNoHumiditySensorIsCreated()
    {
        // Arrange
        var device = CreateReconciled(Facts.Node(Facts.Endpoint(0, 0x21, 0x01, (ZWaveCommandClassId.SensorMultilevel, 4))));

        // Act
        device.ApplyCommand(Received(Humidity(110)), Timestamp);

        // Assert
        Assert.Empty(device.HumiditySensors);
    }

    [Fact]
    public void WhenARainRateArrivesAfterAGeneralPurposeValue_ThenTheRainSensorReplacesTheGenericEntry()
    {
        // Arrange
        var device = CreateReconciled(Facts.Node(Facts.Endpoint(0, 0x21, 0x01, (ZWaveCommandClassId.SensorMultilevel, 4))));
        device.ApplyCommand(Received(new SensorMultilevelReport { SensorType = SensorMultilevelSensorType.GeneralPurposeValue, Scale = 0, Precision = 1, SensorValue = new byte[] { 0x00, 0x7B } }), Timestamp);
        var isGenericEntryInSensorsBefore = device.Sensors.ContainsKey("0-GeneralPurposeValue");

        // Act
        device.ApplyCommand(Received(new SensorMultilevelReport { SensorType = SensorMultilevelSensorType.RainRate, Scale = 0, Precision = 1, SensorValue = new byte[] { 0x00, 0x05 } }), Timestamp);
        device.ApplyCommand(Received(new SensorMultilevelReport { SensorType = SensorMultilevelSensorType.GeneralPurposeValue, Scale = 0, Precision = 1, SensorValue = new byte[] { 0x00, 0x7C } }), Timestamp);

        // Assert
        Assert.True(isGenericEntryInSensorsBefore);
        Assert.Empty(device.Sensors);
        Assert.Equal(0.5m, device.RainSensors[0].RainRate);
        Assert.Equal(12.4m, device.RainSensors[0].TotalRain);
    }

    [Fact]
    public void WhenAReinterviewPlansTheRainSensorAfterAGeneralPurposeValue_ThenTheNextRainReportRemovesTheGenericEntry()
    {
        // Arrange
        var device = CreateReconciled(Facts.Node(Facts.Endpoint(0, 0x21, 0x01, (ZWaveCommandClassId.SensorMultilevel, 5))));
        device.ApplyCommand(Received(new SensorMultilevelReport { SensorType = SensorMultilevelSensorType.GeneralPurposeValue, Scale = 0, Precision = 1, SensorValue = new byte[] { 0x00, 0x7B } }), Timestamp);

        // Without the supported scales, the rain sensor is planned and the command class stays report-defined.
        device.ApplyFacts(Facts.Node(Facts.Endpoint(0, 0x21, 0x01, (ZWaveCommandClassId.SensorMultilevel, 5)).WithReports(
            new SensorMultilevelSupportedSensorReport { BitMask = new byte[] { 0x02, 0x08 } })));
        device.ReconcileComponents();
        var hasBothAfterTheReinterview = device.RainSensors.ContainsKey(0) && device.Sensors.ContainsKey("0-GeneralPurposeValue");

        // Act
        device.ApplyCommand(Received(new SensorMultilevelReport { SensorType = SensorMultilevelSensorType.GeneralPurposeValue, Scale = 0, Precision = 1, SensorValue = new byte[] { 0x00, 0x7C } }), Timestamp);

        // Assert
        Assert.True(hasBothAfterTheReinterview);
        Assert.Empty(device.Sensors);
        Assert.Equal(12.4m, device.RainSensors[0].TotalRain);
    }

    [Fact]
    public void WhenAnUnmappedReadingArrives_ThenAGenericSensorEntryHoldsItWithItsUnit()
    {
        // Arrange
        var device = CreateReconciled(Facts.Node(Facts.Endpoint(0, 0x21, 0x01, (ZWaveCommandClassId.SensorMultilevel, 4))));

        // Act
        device.ApplyCommand(Received(new SensorMultilevelReport { SensorType = SensorMultilevelSensorType.Voltage, Scale = 0, Precision = 1, SensorValue = new byte[] { 0x08, 0xFD } }), Timestamp);

        // Assert
        var sensor = device.Sensors["0-Voltage"];
        Assert.Equal(230.1m, sensor.Value);
        Assert.Equal("V", sensor.Unit);
    }

    [Fact]
    public void WhenUnmappedMeterReadingsArrive_ThenTheGenericEntryHasTheRegistryLabelAndTheLastValue()
    {
        // Arrange
        var device = CreateReconciled(Facts.Node(Facts.Endpoint(0, 0x10, 0x01, (ZWaveCommandClassId.Meter, 3)).WithReports(
            new MeterSupportedReport { MeterType = MeterType.ElectricMeter, RateType = MeterSupportedReportRateType.ImportOnly, MeterReset = false, MST = false, ScaleSupported0 = 0x10 })));

        // Act
        device.ApplyCommand(Received(Volts(230.1m)), Timestamp);
        device.ApplyCommand(Received(Volts(229.8m)), Timestamp);

        // Assert
        var sensor = device.Sensors["0-ElectricVoltage"];
        Assert.Equal("Electric V", sensor.SensorType);
        Assert.Equal(229.8m, sensor.Value);
        Assert.Equal("V", sensor.Unit);
    }

    [Fact]
    public void WhenTheFactsNoLongerContainAComponent_ThenReconciliationRemovesAndDisposesIt()
    {
        // Arrange
        var device = CreateReconciled(Facts.Node(Facts.Endpoint(0, 0x18, 0x01, (ZWaveCommandClassId.CentralScene, 1)).WithReports(new CentralSceneSupportedReport { Payload = new byte[] { 1 } })));
        var button = device.Buttons[1];
        var isCompleted = false;
        using var subscription = button.Subscribe(_ => { }, () => isCompleted = true);

        // Act
        device.ApplyFacts(Facts.Node(Facts.Endpoint(0, 0x18, 0x01)));
        device.ReconcileComponents();

        // Assert
        Assert.Empty(device.Buttons);
        Assert.True(isCompleted);
    }

    [Fact]
    public void WhenAReportCreatedComponentIsNotPlanned_ThenReconciliationKeepsIt()
    {
        // Arrange
        var facts = Facts.Node(Facts.Endpoint(0, 0x21, 0x01, (ZWaveCommandClassId.SensorMultilevel, 4)));
        var device = CreateReconciled(facts);
        device.ApplyCommand(Received(new SensorMultilevelReport { SensorType = SensorMultilevelSensorType.Temperature, Scale = 0, Precision = 1, SensorValue = new byte[] { 0x00, 0xD7 } }), Timestamp);
        var sensor = device.TemperatureSensors[0];

        // Act
        device.ReconcileComponents();

        // Assert
        Assert.Same(sensor, device.TemperatureSensors[0]);
    }

    [Fact]
    public void WhenTheSourceOfASwitchChangesFromBasicToBinarySwitch_ThenTheSwitchIsReplaced()
    {
        // Arrange
        var device = CreateReconciled(Facts.Node(Facts.Endpoint(0, 0x10, 0x01, (ZWaveCommandClassId.Basic, 1))));
        var basicSwitch = device.Switches[0];

        // Act
        device.ApplyFacts(Facts.Node(Facts.Endpoint(0, 0x10, 0x01, (ZWaveCommandClassId.Basic, 1), (ZWaveCommandClassId.SwitchBinary, 1))));
        device.ReconcileComponents();

        // Assert
        Assert.NotSame(basicSwitch, device.Switches[0]);
        Assert.Equal(ZWaveCommandClassId.SwitchBinary, device.Switches[0].Source);
    }

    [Fact]
    public void WhenARootReportOfAnEndpointCommandClassArrives_ThenTheSingleEndpointWithItGetsIt()
    {
        // Arrange
        var device = CreateReconciled(Facts.Node(
            Facts.Endpoint(0, 0x10, 0x01, (ZWaveCommandClassId.MultiChannel, 4), (ZWaveCommandClassId.Meter, 3)),
            Facts.Endpoint(1, 0x10, 0x01, (ZWaveCommandClassId.Meter, 3)).WithReports(
                new MeterSupportedReport { MeterType = MeterType.ElectricMeter, RateType = MeterSupportedReportRateType.ImportOnly, MeterReset = false, MST = false, ScaleSupported0 = 0x04 })));

        // Act
        device.ApplyCommand(Received(Watts(56.7m)), Timestamp);

        // Assert
        Assert.Equal(56.7m, device.Meters[1].MeasuredPower);
        Assert.False(device.Meters.ContainsKey(0));
    }

    [Fact]
    public void WhenACentralSceneNotificationRepeatsTheSequenceNumber_ThenItIsDropped()
    {
        // Arrange
        var device = CreateReconciled(Facts.Node(Facts.Endpoint(0, 0x18, 0x01, (ZWaveCommandClassId.CentralScene, 1)).WithReports(new CentralSceneSupportedReport { Payload = new byte[] { 1 } })));
        var events = new List<ButtonEvent>();
        using var subscription = device.Buttons[1].Subscribe(events.Add);
        var notification = new CentralSceneNotification { SceneNumber = 1, SequenceNumber = 7, KeyAttributes = CentralSceneKeyAttributes.KeyPressed1Time, SlowRefresh = false };

        // Act
        device.ApplyCommand(Received(notification), Timestamp);
        device.ApplyCommand(Received(notification), Timestamp);
        device.ApplyCommand(Received(notification with { SequenceNumber = 8 }), Timestamp);

        // Assert
        Assert.Equal(2, events.Count);
    }

    [Fact]
    public void WhenNotificationsArrive_ThenTheAlarmSensorAndTheGenericEntryAreUpdated()
    {
        // Arrange
        var device = CreateReconciled(Facts.Node(Facts.Endpoint(0, 0x07, 0x01, (ZWaveCommandClassId.Notification, 8)).WithReports(
            new NotificationSupportedReport { V1Alarm = false, BitMask = new byte[] { 0x02 } },
            new NotificationEventSupportedReport { NotificationType = NotificationType.Smoke, BitMask = new byte[] { 0x06 } })));

        // Act
        device.ApplyCommand(Received(new NotificationReport { V1AlarmType = 0, V1AlarmLevel = 0, NotificationStatus = NotificationStatus.On, NotificationType = NotificationType.Smoke, Event = 2 }), Timestamp);

        // Assert
        Assert.True(device.SmokeSensors[0].IsSmokeDetected);
        Assert.Equal(2, device.Notifications["0-Smoke"].Event);
    }

    [Fact]
    public void WhenATamperNotificationArrivesFromAnEndpoint_ThenTheTamperSensorOfTheNodeIsSet()
    {
        // Arrange
        var device = CreateReconciled(Facts.Node(
            Facts.Endpoint(0, 0x07, 0x01, (ZWaveCommandClassId.MultiChannel, 4)),
            Facts.Endpoint(1, 0x07, 0x01, (ZWaveCommandClassId.Notification, 2))));

        // Act
        device.ApplyCommand(Received(new NotificationReport { V1AlarmType = 0, V1AlarmLevel = 0, NotificationStatus = NotificationStatus.On, NotificationType = NotificationType.HomeSecurity, Event = 3 }, endpoint: 1), Timestamp);

        // Assert
        Assert.True(device.Tamper?.IsTampered);
        Assert.Equal(3, device.Notifications["1-HomeSecurity"].Event);
    }

    [Theory]
    [InlineData(0x00)]
    [InlineData(0xFE)]
    public void WhenADoorContactSendsAnIdleForTheWholeHomeSecurityType_ThenItGainsNoPresenceOrTamperSensor(byte notificationEvent)
    {
        // Arrange
        var device = CreateReconciled(ReportDefinedNotifications);
        device.ApplyCommand(Received(Notification(NotificationType.AccessControl, 0x16)), Timestamp);

        // Act
        device.ApplyCommand(Received(Notification(NotificationType.HomeSecurity, notificationEvent)), Timestamp);

        // Assert
        Assert.Equal(DoorState.Open, device.DoorSensors[0].DoorState);
        Assert.Empty(device.PresenceSensors);
        Assert.Null(device.Tamper);
    }

    [Fact]
    public void WhenAMotionSensorSendsAnIdleForTheWholeHomeSecurityType_ThenItClearsThePresenceAndGainsNoTamperSensor()
    {
        // Arrange
        var device = CreateReconciled(ReportDefinedNotifications);
        device.ApplyCommand(Received(Notification(NotificationType.HomeSecurity, 0x08)), Timestamp);

        // Act
        device.ApplyCommand(Received(Notification(NotificationType.HomeSecurity, 0)), Timestamp);

        // Assert
        Assert.False(device.PresenceSensors[0].IsPresent);
        Assert.Null(device.Tamper);
    }

    [Fact]
    public void WhenAnIdleForTheWholeHomeSecurityTypeArrives_ThenTheExistingPresenceAndTamperSensorsAreCleared()
    {
        // Arrange
        var device = CreateReconciled(ReportDefinedNotifications);
        device.ApplyCommand(Received(Notification(NotificationType.HomeSecurity, 0x08)), Timestamp);
        device.ApplyCommand(Received(Notification(NotificationType.HomeSecurity, 0x03)), Timestamp);

        // Act
        device.ApplyCommand(Received(Notification(NotificationType.HomeSecurity, 0)), Timestamp);

        // Assert
        Assert.False(device.PresenceSensors[0].IsPresent);
        Assert.False(device.Tamper?.IsTampered);
    }

    [Theory]
    [InlineData(NotificationType.Smoke, 0x00, null, "Smoke")]
    [InlineData(NotificationType.Co, 0x00, null, "CarbonMonoxide")]
    [InlineData(NotificationType.Water, 0xFE, null, "Leak")]
    [InlineData(NotificationType.Water, 0x00, (byte)0x02, "Leak")]
    [InlineData(NotificationType.HomeSecurity, 0x00, (byte)0x08, "Presence")]
    [InlineData(NotificationType.HomeSecurity, 0x00, (byte)0x03, "Tamper")]
    public void WhenTheFirstNotificationClearsOneKnownState_ThenOnlyItsComponentIsCreated(NotificationType notificationType, byte notificationEvent, byte? endedState, string expectedState)
    {
        // Arrange
        var device = CreateReconciled(ReportDefinedNotifications);

        // Act
        device.ApplyCommand(Received(Notification(notificationType, notificationEvent, endedState)), Timestamp);

        // Assert
        Assert.Equal([(expectedState, false)], GetStates(device));
    }

    [Theory]
    [InlineData(1, "Smoke")]
    [InlineData(2, "CarbonMonoxide")]
    [InlineData(5, "Leak")]
    public void WhenTheFirstSensorAlarmClearsItsState_ThenOnlyItsComponentIsCreated(byte sensorType, string expectedState)
    {
        // Arrange
        var device = CreateReconciled(ReportDefinedNotifications);

        // Act
        device.ApplyCommand(Received(new SensorAlarmReport { SourceNodeId = 20, SensorType = sensorType, SensorState = 0, Seconds = 0 }), Timestamp);

        // Assert
        Assert.Equal([(expectedState, false)], GetStates(device));
    }

    [Theory]
    [InlineData(2, "Smoke")]
    [InlineData(3, "CarbonMonoxide")]
    [InlineData(6, "Leak")]
    [InlineData(8, "Tamper")]
    [InlineData(12, "Presence")]
    public void WhenTheFirstBinarySensorReportIsIdle_ThenOnlyItsComponentIsCreated(byte sensorType, string expectedState)
    {
        // Arrange
        var device = CreateReconciled(ReportDefinedNotifications);

        // Act
        device.ApplyCommand(Received(new SensorBinaryReport { SensorValue = SensorBinarySensorValue.Idle, SensorType = sensorType }), Timestamp);

        // Assert
        Assert.Equal([(expectedState, false)], GetStates(device));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(null, null)]
    public void WhenTheLifelineIsKnown_ThenTheDeviceShowsTheHintOnlyWhenItMissesTheController(bool? isControllerInLifeline, bool? isLifelineMissing)
    {
        // Arrange
        var device = TestDevices.CreateDevice();

        // Act
        device.ApplyLifeline(isControllerInLifeline);

        // Assert
        Assert.Equal(isLifelineMissing, device.IsLifelineMissing);
    }

    [Fact]
    public void WhenNoNameIsConfigured_ThenTheTitleIsTheModelAndTheNodeIdAndAConfiguredNameWins()
    {
        // Arrange
        var device = TestDevices.CreateDevice();
        device.DeviceDescription = new ZWaveDeviceDescription(0x013C, 0x0001, 0x0003, "Philio Technology Corp", "PAN11", "Smart Plug", new ZWaveVersion(0, 0), new ZWaveVersion(255, 255), null, null, null, null, null, []);
        var titleWithoutName = device.Title;

        // Act
        device.Hub.DeviceConfigurations = new() { [20] = new ZWaveDeviceConfiguration { Name = "Kitchen plug" } };

        // Assert
        Assert.Equal("PAN11 (20)", titleWithoutName);
        Assert.Equal("Kitchen plug", device.Title);
        Assert.Equal("Philio Technology Corp", device.Manufacturer);
    }

    [Fact]
    public void WhenTheStickBelongsToAnotherNetwork_ThenTheConfiguredNameIsNotApplied()
    {
        // Arrange
        var device = TestDevices.CreateDevice();
        device.Hub.DeviceConfigurations = new() { [20] = new ZWaveDeviceConfiguration { Name = "Kitchen plug" } };
        device.Hub.HomeId = 0x11111111;

        // Act
        device.Hub.ConnectedHomeId = 0x22222222;

        // Assert
        Assert.Equal("Node 20", device.Title);
    }

    [Fact]
    public void WhenTheDeviceIsDisposed_ThenItsComponentsAreDisposed()
    {
        // Arrange
        var time = new FakeTimeProvider();
        var device = TestDevices.CreateDevice(20, time);
        device.ApplyFacts(Facts.Node(Facts.Endpoint(0, 0x18, 0x01, (ZWaveCommandClassId.CentralScene, 1), (ZWaveCommandClassId.Notification, 2)).WithReports(new CentralSceneSupportedReport { Payload = new byte[] { 1 } })));
        device.ReconcileComponents();
        device.ApplyCommand(Received(new NotificationReport { V1AlarmType = 0, V1AlarmLevel = 0, NotificationStatus = NotificationStatus.On, NotificationType = NotificationType.HomeSecurity, Event = 3 }), Timestamp);
        var isCompleted = false;
        using var subscription = device.Buttons[1].Subscribe(_ => { }, () => isCompleted = true);

        // Act
        device.Dispose();
        time.Advance(ZWaveTamperSensor.ResetTimeout);

        // Assert
        Assert.True(isCompleted);
        Assert.True(device.Tamper?.IsTampered);
    }

    [Fact]
    public async Task WhenTheStickIsNotConnected_ThenEveryOperationReturnsATaskThatFailsAsNotConnected()
    {
        // Arrange
        var device = CreateReconciled(Plug);

        // Act
        Task[] operations =
        [
            device.Switches[0].TurnOnAsync(CancellationToken.None),
            device.PingAsync(CancellationToken.None),
            device.RefreshAsync(CancellationToken.None),
            device.ReinterviewAsync(CancellationToken.None),
            device.SetConfigurationParameterAsync(1, 5, 1, CancellationToken.None)
        ];

        // Assert
        foreach (var operation in operations)
        {
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => operation);
            Assert.Equal("The Z-Wave stick is not connected.", exception.Message);
        }
    }

    [Theory]
    [InlineData(-1, 1)]
    [InlineData(256, 1)]
    [InlineData(1, 3)]
    public async Task WhenAConfigurationParameterIsOutOfRange_ThenTheOperationThrows(int number, int size)
    {
        // Arrange
        var device = TestDevices.CreateDevice();

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => device.SetConfigurationParameterAsync(number, 1, size, CancellationToken.None));
    }

    [Theory]
    [InlineData(128, 1)]
    [InlineData(-129, 1)]
    [InlineData(32768, 2)]
    public async Task WhenAConfigurationValueDoesNotFitItsSize_ThenTheOperationThrowsAlsoWhileTheStickIsNotConnected(int value, int size)
    {
        // Arrange
        var device = TestDevices.CreateDevice();

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => device.SetConfigurationParameterAsync(1, value, size, CancellationToken.None));
        Assert.Equal("value", exception.ParamName);
    }

    private static NotificationReport Notification(NotificationType notificationType, byte notificationEvent, byte? endedState = null) => new()
    {
        V1AlarmType = 0,
        V1AlarmLevel = 0,
        NotificationStatus = NotificationStatus.On,
        NotificationType = notificationType,
        Event = notificationEvent,
        EventParameter = endedState is { } state ? new byte[] { state } : null
    };

    // The alarm, presence and tamper states of the components that exist.
    private static (string State, bool IsSet)[] GetStates(ZWaveDevice device)
    {
        (string State, bool? IsSet)[] states =
        [
            ("Smoke", device.SmokeSensors.GetValueOrDefault(0)?.IsSmokeDetected),
            ("CarbonMonoxide", device.CarbonMonoxideSensors.GetValueOrDefault(0)?.IsCarbonMonoxideDetected),
            ("Leak", device.WaterLeakSensors.GetValueOrDefault(0)?.IsLeakDetected),
            ("Presence", device.PresenceSensors.GetValueOrDefault(0)?.IsPresent),
            ("Tamper", device.Tamper?.IsTampered)
        ];
        return [.. states.Where(item => item.IsSet is not null).Select(item => (item.State, item.IsSet!.Value))];
    }

    private static ZWaveDevice CreateReconciled(ZWaveNodeFacts facts)
    {
        var device = TestDevices.CreateDevice();
        device.ApplyFacts(facts);
        device.ReconcileComponents();
        return device;
    }

    private static ZWaveReceivedCommand Received(IZWaveCommand command, byte endpoint = 0) =>
        new(command, endpoint, ZWaveEncapsulationLayers.None, null);

    private static SensorMultilevelReport Humidity(sbyte percent) => new()
    {
        SensorType = SensorMultilevelSensorType.RelativeHumidity,
        Scale = 0,
        Precision = 0,
        SensorValue = new[] { unchecked((byte)percent) }
    };

    private static MeterReport Watts(decimal value) => new()
    {
        MeterType = MeterType.ElectricMeter,
        RateType = MeterReportRateType.Import,
        Precision = 1,
        ScaleBits10 = 2,
        ScaleBit2 = false,
        MeterValue = new byte[] { (byte)((int)(value * 10) >> 8), (byte)(int)(value * 10) }
    };

    private static MeterReport Volts(decimal value) => Watts(value) with { ScaleBits10 = 0, ScaleBit2 = true };
}
