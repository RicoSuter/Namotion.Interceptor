using Namotion.Devices.ZWave.Mapping;
using Namotion.Devices.ZWave.Tests.Testing;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave.Tests.Mapping;

public class ZWaveComponentPlannerTests
{
    private const byte BinarySwitchClass = 0x10;
    private const byte MultilevelSwitchClass = 0x11;
    private const byte MultilevelSensorClass = 0x21;

    [Fact]
    public void WhenANodeHasABinarySwitch_ThenItGetsASwitch()
    {
        // Arrange
        var node = Facts.Node(Facts.Endpoint(0, BinarySwitchClass, 0x01, (ZWaveCommandClassId.SwitchBinary, 1)));

        // Act
        var plan = ZWaveComponentPlanner.Plan(node);

        // Assert
        Assert.Equal(ZWaveCommandClassId.SwitchBinary, plan.Components[new ZWaveComponentKey(ZWaveComponentKind.Switch, 0)]);
    }

    [Fact]
    public void WhenANodeHasEndpoints_ThenTheRootGetsNoComponentOfTheirCommandClasses()
    {
        // Arrange
        var node = Facts.Node(
            Facts.Endpoint(0, BinarySwitchClass, 0x01, (ZWaveCommandClassId.SwitchBinary, 1), (ZWaveCommandClassId.MultiChannel, 4)),
            Facts.Endpoint(1, BinarySwitchClass, 0x01, (ZWaveCommandClassId.SwitchBinary, 1)),
            Facts.Endpoint(2, BinarySwitchClass, 0x01, (ZWaveCommandClassId.SwitchBinary, 1)));

        // Act
        var plan = ZWaveComponentPlanner.Plan(node);

        // Assert
        Assert.Equal(new[] { 1, 2 }, plan.Components.Keys.Where(key => key.Kind == ZWaveComponentKind.Switch).Select(key => (int)key.Endpoint).Order());
    }

    [Theory]
    [InlineData(BinarySwitchClass, (int)ZWaveComponentKind.Switch)]
    [InlineData(MultilevelSwitchClass, (int)ZWaveComponentKind.Dimmer)]
    public void WhenBasicIsOnAnActuatorWithoutASwitchCommandClass_ThenBasicBecomesItsComponent(byte genericDeviceClass, int expected)
    {
        // Arrange
        var node = Facts.Node(Facts.Endpoint(0, genericDeviceClass, 0x01, (ZWaveCommandClassId.Basic, 1)));

        // Act
        var plan = ZWaveComponentPlanner.Plan(node);

        // Assert
        Assert.Equal(ZWaveCommandClassId.Basic, plan.Components[new ZWaveComponentKey((ZWaveComponentKind)expected, 0)]);
    }

    [Fact]
    public void WhenBasicIsOnASensorOrBesideABinarySwitch_ThenItIsIgnored()
    {
        // Arrange
        var sensor = Facts.Node(Facts.Endpoint(0, MultilevelSensorClass, 0x01, (ZWaveCommandClassId.Basic, 1)));
        var plug = Facts.Node(Facts.Endpoint(0, BinarySwitchClass, 0x01, (ZWaveCommandClassId.Basic, 1), (ZWaveCommandClassId.SwitchBinary, 1)));

        // Act
        var sensorPlan = ZWaveComponentPlanner.Plan(sensor);
        var plugPlan = ZWaveComponentPlanner.Plan(plug);

        // Assert
        Assert.Empty(sensorPlan.Components);
        Assert.Equal(ZWaveCommandClassId.SwitchBinary, Assert.Single(plugPlan.Components).Value);
    }

    [Theory]
    [InlineData(MultilevelSwitchClass, 0x05, (int)ZWaveComponentKind.RollerShutter)]
    [InlineData(0x09, 0x01, (int)ZWaveComponentKind.RollerShutter)]
    [InlineData(MultilevelSwitchClass, 0x01, (int)ZWaveComponentKind.Dimmer)]
    public void WhenAMultilevelSwitchIsPlanned_ThenMotorControlClassesAreRollerShutters(byte genericDeviceClass, byte specificDeviceClass, int expected)
    {
        // Arrange
        var node = Facts.Node(Facts.Endpoint(0, genericDeviceClass, specificDeviceClass, (ZWaveCommandClassId.SwitchMultilevel, 4)));

        // Act
        var plan = ZWaveComponentPlanner.Plan(node);

        // Assert
        Assert.Equal((ZWaveComponentKind)expected, Assert.Single(plan.Components).Key.Kind);
    }

    [Fact]
    public void WhenAMultilevelSensorListsItsTypes_ThenMappedTypesGetTheirComponentsAndOthersGoToSensors()
    {
        // Arrange
        var node = Facts.Node(Facts.Endpoint(0, MultilevelSensorClass, 0x01, (ZWaveCommandClassId.SensorMultilevel, 5)).WithReports(
            new SensorMultilevelSupportedSensorReport { BitMask = new byte[] { 0x11, 0x40 } },
            new SensorMultilevelSupportedScaleReport { SensorType = SensorMultilevelSensorType.Temperature, ScaleBitMask = 0x01 },
            new SensorMultilevelSupportedScaleReport { SensorType = SensorMultilevelSensorType.RelativeHumidity, ScaleBitMask = 0x01 },
            new SensorMultilevelSupportedScaleReport { SensorType = SensorMultilevelSensorType.Voltage, ScaleBitMask = 0x01 }));

        // Act
        var plan = ZWaveComponentPlanner.Plan(node);

        // Assert
        Assert.Contains(new ZWaveComponentKey(ZWaveComponentKind.TemperatureSensor, 0), plan.Components.Keys);
        Assert.Contains(new ZWaveComponentKey(ZWaveComponentKind.HumiditySensor, 0), plan.Components.Keys);
        Assert.Contains(new ZWaveComponentKey(ZWaveComponentKind.Sensor, 0, Name: "Voltage"), plan.Components.Keys);
        Assert.Equal(3, plan.Components.Count);
    }

    [Fact]
    public void WhenAnEndpointHasRainRate_ThenTheGeneralPurposeValueIsPartOfTheRainSensor()
    {
        // Arrange
        var node = Facts.Node(Facts.Endpoint(0, MultilevelSensorClass, 0x01, (ZWaveCommandClassId.SensorMultilevel, 5)).WithReports(
            new SensorMultilevelSupportedSensorReport { BitMask = new byte[] { 0x02, 0x08 } }));

        // Act
        var plan = ZWaveComponentPlanner.Plan(node);

        // Assert
        Assert.Equal(new ZWaveComponentKey(ZWaveComponentKind.RainSensor, 0), Assert.Single(plan.Components).Key);
    }

    [Fact]
    public void WhenASensorTypeHasNoSupportedScaleReport_ThenItsComponentsComeFromReportsAndOnlyAContractAtScaleZeroIsPlanned()
    {
        // Arrange
        var node = Facts.Node(Facts.Endpoint(0, MultilevelSensorClass, 0x01, (ZWaveCommandClassId.SensorMultilevel, 5)).WithReports(
            new SensorMultilevelSupportedSensorReport { BitMask = new byte[] { 0x05 } }));

        // Act
        var plan = ZWaveComponentPlanner.Plan(node);

        // Assert
        Assert.Equal(new ZWaveComponentKey(ZWaveComponentKind.TemperatureSensor, 0), Assert.Single(plan.Components).Key);
        Assert.True(plan.IsReportDefined(new ZWaveComponentKey(ZWaveComponentKind.LightSensor, 0), ZWaveCommandClassId.SensorMultilevel));
    }

    [Fact]
    public void WhenAMultilevelSensorHasNoSupportedReport_ThenItsComponentsComeFromReports()
    {
        // Arrange
        var node = Facts.Node(Facts.Endpoint(0, MultilevelSensorClass, 0x01, (ZWaveCommandClassId.SensorMultilevel, 4)));

        // Act
        var plan = ZWaveComponentPlanner.Plan(node);

        // Assert
        Assert.Empty(plan.Components);
        Assert.True(plan.IsReportDefined(new ZWaveComponentKey(ZWaveComponentKind.TemperatureSensor, 0), ZWaveCommandClassId.SensorMultilevel));
        Assert.False(plan.IsReportDefined(new ZWaveComponentKey(ZWaveComponentKind.TemperatureSensor, 1), ZWaveCommandClassId.SensorMultilevel));
    }

    [Fact]
    public void WhenAMeterSupportsKilowattHoursWattsAndVolts_ThenItGetsAMeterAndAVoltageEntry()
    {
        // Arrange
        var node = Facts.Node(Facts.Endpoint(0, BinarySwitchClass, 0x01, (ZWaveCommandClassId.Meter, 3)).WithReports(
            new MeterSupportedReport { MeterType = MeterType.ElectricMeter, RateType = MeterSupportedReportRateType.ImportOnly, MeterReset = true, MST = false, ScaleSupported0 = 0x15 }));

        // Act
        var plan = ZWaveComponentPlanner.Plan(node);

        // Assert
        Assert.Contains(new ZWaveComponentKey(ZWaveComponentKind.Meter, 0), plan.Components.Keys);
        Assert.Contains(new ZWaveComponentKey(ZWaveComponentKind.Sensor, 0, Name: "ElectricVoltage"), plan.Components.Keys);
        Assert.Equal(2, plan.Components.Count);
    }

    [Fact]
    public void WhenNotificationEventsAreSupported_ThenTheMatchingSensorsTheTamperAndTheGenericEntriesArePlanned()
    {
        // Arrange
        var node = Facts.Node(Facts.Endpoint(0, 0x07, 0x01, (ZWaveCommandClassId.Notification, 8)).WithReports(
            new NotificationSupportedReport { V1Alarm = false, BitMask = new byte[] { 0x82 } },
            new NotificationEventSupportedReport { NotificationType = NotificationType.Smoke, BitMask = new byte[] { 0x06 } },
            new NotificationEventSupportedReport { NotificationType = NotificationType.HomeSecurity, BitMask = new byte[] { 0x08, 0x01 } }));

        // Act
        var plan = ZWaveComponentPlanner.Plan(node);

        // Assert
        Assert.Contains(new ZWaveComponentKey(ZWaveComponentKind.SmokeSensor, 0), plan.Components.Keys);
        Assert.Contains(new ZWaveComponentKey(ZWaveComponentKind.PresenceSensor, 0), plan.Components.Keys);
        Assert.Contains(new ZWaveComponentKey(ZWaveComponentKind.Tamper, 0), plan.Components.Keys);
        Assert.Contains(new ZWaveComponentKey(ZWaveComponentKind.Notification, 0, Name: "Smoke"), plan.Components.Keys);
        Assert.Contains(new ZWaveComponentKey(ZWaveComponentKind.Notification, 0, Name: "HomeSecurity"), plan.Components.Keys);
        Assert.False(plan.IsReportDefined(new ZWaveComponentKey(ZWaveComponentKind.DoorSensor, 0), ZWaveCommandClassId.Notification));
    }

    [Fact]
    public void WhenNotificationListsNoEvents_ThenItsComponentsComeFromReportsAlsoForTheNodeTamper()
    {
        // Arrange
        var node = Facts.Node(
            Facts.Endpoint(0, 0x07, 0x01, (ZWaveCommandClassId.MultiChannel, 4)),
            Facts.Endpoint(1, 0x07, 0x01, (ZWaveCommandClassId.Notification, 2)));

        // Act
        var plan = ZWaveComponentPlanner.Plan(node);

        // Assert
        Assert.True(plan.IsReportDefined(new ZWaveComponentKey(ZWaveComponentKind.DoorSensor, 1), ZWaveCommandClassId.Notification));
        Assert.True(plan.IsReportDefined(new ZWaveComponentKey(ZWaveComponentKind.Tamper, 0), ZWaveCommandClassId.Notification));
    }

    [Fact]
    public void WhenCentralSceneListsThreeScenesAndBatteryIsSupported_ThenThreeButtonsAndABatteryArePlanned()
    {
        // Arrange
        var node = Facts.Node(Facts.Endpoint(0, 0x18, 0x01, (ZWaveCommandClassId.CentralScene, 1), (ZWaveCommandClassId.Battery, 1)).WithReports(
            new CentralSceneSupportedReport { Payload = new byte[] { 3 } }));

        // Act
        var plan = ZWaveComponentPlanner.Plan(node);

        // Assert
        Assert.Equal(new[] { 1, 2, 3 }, plan.Components.Keys.Where(key => key.Kind == ZWaveComponentKind.Button).Select(key => key.Scene).Order());
        Assert.Contains(new ZWaveComponentKey(ZWaveComponentKind.Battery, 0), plan.Components.Keys);
    }

    [Fact]
    public void WhenBinarySensorAndSensorAlarmListTheirTypes_ThenMappedTypesGetSensorsAndOthersGenericEntries()
    {
        // Arrange
        var node = Facts.Node(Facts.Endpoint(0, 0x20, 0x01, (ZWaveCommandClassId.SensorBinary, 2), (ZWaveCommandClassId.SensorAlarm, 1)).WithReports(
            new SensorBinarySupportedSensorReport { BitMask = new byte[] { 0x80, 0x04 } },
            new SensorAlarmSupportedReport { BitMask = new byte[] { 0x12 } }));

        // Act
        var plan = ZWaveComponentPlanner.Plan(node);

        // Assert
        Assert.Contains(new ZWaveComponentKey(ZWaveComponentKind.DoorSensor, 0), plan.Components.Keys);
        Assert.Contains(new ZWaveComponentKey(ZWaveComponentKind.Sensor, 0, Name: "BinaryFreeze"), plan.Components.Keys);
        Assert.Contains(new ZWaveComponentKey(ZWaveComponentKind.SmokeSensor, 0), plan.Components.Keys);
        Assert.Contains(new ZWaveComponentKey(ZWaveComponentKind.Notification, 0, Name: "SensorAlarmHeat"), plan.Components.Keys);
    }
}
