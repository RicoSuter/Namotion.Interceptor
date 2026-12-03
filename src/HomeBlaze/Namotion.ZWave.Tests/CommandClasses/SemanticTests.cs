using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Tests.CommandClasses;

public class SemanticTests
{
    [Fact]
    public void WhenAMultilevelSensorReports_ThenTheValueAndUnitAreRead()
    {
        // Act
        var celsius = Decode<SensorMultilevelReport>(0x31, 0x05, 0x01, 0x22, 0x00, 0xE6);
        var fahrenheit = Decode<SensorMultilevelReport>(0x31, 0x05, 0x01, 0x2A, 0x02, 0xD5);

        // Assert
        Assert.Equal(23.0m, celsius.Value);
        Assert.Equal("°C", celsius.ScaleDefinition!.Unit);
        Assert.Equal(72.5m, fahrenheit.Value);
        Assert.Equal("°F", fahrenheit.ScaleDefinition!.Unit);
    }

    [Theory]
    [InlineData(0x01, "Percentage", "%")]
    [InlineData(0x09, "Absolute", "g/m³")]
    public void WhenAHumidityControlSetpointReports_ThenItsScaleHasItsUnit(byte precisionScaleSize, string label, string unit)
    {
        // Act
        var report = Decode<HumidityControlSetpointReport>(0x64, 0x03, 0x01, precisionScaleSize, 0x2D);

        // Assert
        Assert.Equal(label, report.ScaleDefinition!.Label);
        Assert.Equal(unit, report.ScaleDefinition.Unit);
    }

    [Fact]
    public void WhenAMeterReports_ThenTheValuePreviousValueAndScaleAreRead()
    {
        // Act
        var report = Decode<MeterReport>(0x32, 0x02, 0x21, 0x34, 0x00, 0x00, 0x03, 0xE8, 0x00, 0x3C, 0x00, 0x00, 0x03, 0x84, 0x00);

        // Assert
        Assert.Equal(100.0m, report.Value);
        Assert.Equal(90.0m, report.PreviousValue);
        Assert.Equal(2, report.Scale);
        Assert.Equal("W", report.ScaleDefinition!.Unit);
    }

    [Fact]
    public void WhenAMeterScaleIsSeven_ThenScale2ExtendsIt()
    {
        // Act
        var report = Decode<MeterReport>(0x32, 0x02, 0xA1, 0x19, 0x05, 0x00, 0x00, 0x01);

        // Assert
        Assert.Equal(8, report.Scale);
        Assert.Equal("kVarh", report.ScaleDefinition!.Unit);
        Assert.Equal(5m, report.Value);
    }

    [Theory]
    [InlineData(0x22, "°C")]
    [InlineData(0x2A, "°F")]
    [InlineData(0x3A, null)]
    public void WhenAThermostatSetpointReportsAScale_ThenItHasTheUnitOfThatScale(byte precisionScaleSize, string? unit)
    {
        // Act
        var report = Decode<ThermostatSetpointReport>(0x43, 0x03, 0x01, precisionScaleSize, 0x00, 0xD7);

        // Assert
        Assert.Equal(unit, report.ScaleDefinition?.Unit);
    }

    [Fact]
    public void WhenCreatingAThermostatSetpoint_ThenTheValueIsEncodedWithItsPrecision()
    {
        // Act
        var set = ThermostatSetpointSet.Create(ThermostatSetpointSetpointType.Heating1, 21.5m, scale: 0);
        var payload = set.Encode(1)[2..];
        var report = Decode<ThermostatSetpointReport>([0x43, 0x03, .. payload]);

        // Assert
        Assert.Equal(new byte[] { 0x43, 0x01, 0x01, 0x22, 0x00, 0xD7 }, set.Encode(1));
        Assert.Equal(21.5m, report.SetpointValue);
    }

    [Fact]
    public void WhenAThermostatSetpointNeedsALowerPrecision_ThenTheOriginalValueIsRoundedOnce()
    {
        // Act
        var set = ThermostatSetpointSet.Create(ThermostatSetpointSetpointType.Heating1, 1059.6736344614578m, scale: 1);

        // Assert
        Assert.Equal(new byte[] { 0x43, 0x01, 0x01, 0xCC, 0x3F, 0x29, 0x56, 0x22 }, set.Encode(1));
    }

    [Theory]
    [InlineData(0x55, (byte)85, false)]
    [InlineData(0xFF, null, true)]
    public void WhenABatteryReports_ThenTheLevelOrTheLowWarningIsRead(byte level, byte? expectedLevel, bool expectedLow)
    {
        // Act
        var report = Decode<BatteryReport>(0x80, 0x03, level);

        // Assert
        Assert.Equal(expectedLevel, report.Level);
        Assert.Equal(expectedLow, report.IsLow);
    }

    [Theory]
    [InlineData(0x00, false)]
    [InlineData(0xFF, true)]
    [InlineData(0xFE, null)]
    public void WhenABinarySwitchReports_ThenItsStateIsRead(byte value, bool? expected)
    {
        // Act
        var report = Decode<SwitchBinaryReport>(0x25, 0x03, value);

        // Assert
        Assert.Equal(expected, report.IsOn);
    }

    [Theory]
    [InlineData(0x00, (byte)0)]
    [InlineData(0x63, (byte)99)]
    [InlineData(0xFF, (byte)99)]
    [InlineData(0xFE, null)]
    public void WhenAMultilevelSwitchReports_ThenItsLevelIsRead(byte value, byte? expected)
    {
        // Act
        var multilevel = Decode<SwitchMultilevelReport>(0x26, 0x03, value);
        var basic = Decode<BasicReport>(0x20, 0x03, value);

        // Assert
        Assert.Equal(expected, multilevel.CurrentLevel);
        Assert.Equal(expected, basic.CurrentLevel);
    }

    [Theory]
    [InlineData(0x00, false)]
    [InlineData(0xFF, true)]
    public void WhenABinarySensorReports_ThenDetectionIsRead(byte value, bool expected)
    {
        // Act
        var report = Decode<SensorBinaryReport>(0x30, 0x03, value);

        // Assert
        Assert.Equal(expected, report.IsDetected);
    }

    [Fact]
    public void WhenACentralSceneKeyIsPressedTwice_ThenThePressCountIsTwo()
    {
        // Act
        var notification = Decode<CentralSceneNotification>(0x5B, 0x03, 0x07, 0x03, 0x01);

        // Assert
        Assert.Equal(2, notification.PressCount);
        Assert.Equal((byte)1, notification.SceneNumber);
    }

    [Fact]
    public void WhenCentralSceneScenesShareTheirKeyAttributes_ThenEverySceneGetsThem()
    {
        // Act
        var identical = Decode<CentralSceneSupportedReport>(0x5B, 0x02, 0x03, 0x03, 0x0F);
        var perScene = Decode<CentralSceneSupportedReport>(0x5B, 0x02, 0x02, 0x02, 0x01, 0x09);

        // Assert
        Assert.Equal((byte)3, identical.SupportedScenes);
        Assert.Equal<CentralSceneKeyAttributes>(
            [CentralSceneKeyAttributes.KeyPressed1Time, CentralSceneKeyAttributes.KeyReleased, CentralSceneKeyAttributes.KeyHeldDown, CentralSceneKeyAttributes.KeyPressed2Times],
            identical.GetSupportedKeyAttributes(3));
        Assert.Equal<CentralSceneKeyAttributes>([CentralSceneKeyAttributes.KeyPressed1Time], perScene.GetSupportedKeyAttributes(1));
        Assert.Equal<CentralSceneKeyAttributes>([CentralSceneKeyAttributes.KeyPressed1Time, CentralSceneKeyAttributes.KeyPressed2Times], perScene.GetSupportedKeyAttributes(2));
        Assert.Empty(perScene.GetSupportedKeyAttributes(3));
    }

    [Fact]
    public void WhenADoorOpens_ThenTheStateAndVariableAreFound()
    {
        // Act
        var report = Decode<NotificationReport>(0x71, 0x05, 0x00, 0x00, 0x00, 0xFF, 0x06, 0x16, 0x00);

        // Assert
        Assert.False(report.IsIdle);
        Assert.Equal("Door state", report.Variable!.Name);
        Assert.Equal("Window/door is open", report.State!.Label);
    }

    [Fact]
    public void WhenANotificationBecomesIdle_ThenTheVariableNamedByTheParameterIsFound()
    {
        // Act
        var report = Decode<NotificationReport>(0x71, 0x05, 0x00, 0x00, 0x00, 0xFF, 0x05, 0x00, 0x01, 0x02);

        // Assert
        Assert.True(report.IsIdle);
        Assert.Equal("Sensor status", report.Variable!.Name);
        Assert.Null(report.State);
    }

    [Theory]
    [InlineData((byte)0xFE, (byte)0x16)]
    [InlineData((byte)0xFF, (byte)0xFE)]
    public void WhenAReportSaysNoNotificationIsPending_ThenTheTypeIsIdleWithoutAState(byte status, byte notificationEvent)
    {
        // Act
        var report = Decode<NotificationReport>(0x71, 0x05, 0x00, 0x00, 0x00, status, 0x06, notificationEvent, 0x01, 0x16);

        // Assert
        Assert.True(report.IsIdle);
        Assert.Null(report.Variable);
        Assert.Null(report.State);
        Assert.Null(report.EventDefinition);
        Assert.Equal("Access Control", report.TypeDefinition!.Name);
    }

    [Fact]
    public void WhenAVersion1AlarmReports_ThenNoNotificationTypeIsKnown()
    {
        // Act
        var report = Decode<NotificationReport>(0x71, 0x05, 0x15, 0x01);

        // Assert
        Assert.Equal((byte)0x15, report.V1AlarmType);
        Assert.Null(report.TypeDefinition);
        Assert.Null(report.State);
        Assert.False(report.IsIdle);
    }

    [Theory]
    [InlineData(new byte[] { 0x05, 0x01, 0xFF }, -1)]
    [InlineData(new byte[] { 0x05, 0x02, 0x01, 0x00 }, 256)]
    [InlineData(new byte[] { 0x05, 0x04, 0x00, 0x01, 0x00, 0x00 }, 65536)]
    public void WhenAConfigurationParameterReports_ThenItsSignedValueIsRead(byte[] payload, int expected)
    {
        // Act
        var report = Decode<ConfigurationReport>([0x70, 0x06, .. payload]);

        // Assert
        Assert.Equal(expected, report.Value);
    }

    [Fact]
    public void WhenCreatingAConfigurationSet_ThenTheValueFitsTheSize()
    {
        // Act
        var bytes = ConfigurationSet.Create(5, -1, 2).Encode(1);

        // Assert
        Assert.Equal(new byte[] { 0x70, 0x04, 0x05, 0x02, 0xFF, 0xFF }, bytes);
        Assert.Throws<ArgumentOutOfRangeException>(() => ConfigurationSet.Create(5, 300, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ConfigurationSet.Create(5, 1, 3));
    }

    [Fact]
    public void WhenSupportedReportsListBits_ThenTheValuesStartAtTheRightOffset()
    {
        // Act
        var sensors = Decode<SensorMultilevelSupportedSensorReport>(0x31, 0x02, 0x11);
        var notifications = Decode<NotificationSupportedReport>(0x71, 0x08, 0x01, 0x62);
        var meter = Decode<MeterSupportedReport>(0x32, 0x04, 0x01, 0x85, 0x01, 0x03);
        var binarySensors = Decode<SensorBinarySupportedSensorReport>(0x30, 0x04, 0x05, 0x01);
        var alarms = Decode<SensorAlarmSupportedReport>(0x9C, 0x04, 0x01, 0x05);

        // Assert
        Assert.Equal<SensorMultilevelSensorType>([SensorMultilevelSensorType.Temperature, SensorMultilevelSensorType.RelativeHumidity], sensors.GetSupportedSensorTypes());
        Assert.Equal<NotificationType>([NotificationType.Smoke, NotificationType.Water, NotificationType.AccessControl], notifications.GetSupportedNotificationTypes());
        Assert.Equal<int>([0, 2, 7, 8], meter.GetSupportedScales());
        Assert.Equal<byte>([2, 8], binarySensors.GetSupportedSensorTypes());
        Assert.Equal<byte>([0, 2], alarms.GetSupportedSensorTypes());
    }

    [Fact]
    public void WhenAThermostatSetpointSupportedReportSetsBits_ThenInterpretationAReadsBitsThreeToElevenAsTheTypesSevenToFifteen()
    {
        // Act
        var report = Decode<ThermostatSetpointSupportedReport>(0x43, 0x05, 0x8F, 0x08);

        // Assert
        Assert.Equal<ThermostatSetpointSetpointType>(
            [ThermostatSetpointSetpointType.Heating1, ThermostatSetpointSetpointType.Cooling1, ThermostatSetpointSetpointType.Furnace, ThermostatSetpointSetpointType.EnergySaveHeating, ThermostatSetpointSetpointType.FullPower],
            report.GetSupportedSetpointTypes());
        Assert.Equal<ThermostatSetpointSetpointType>(
            [ThermostatSetpointSetpointType.Heating1, ThermostatSetpointSetpointType.Cooling1, ThermostatSetpointSetpointType.Furnace, ThermostatSetpointSetpointType.EnergySaveHeating],
            report.GetSupportedSetpointTypesOfInterpretationB());
    }

    [Fact]
    public void WhenCreatingAThermostatSetpointSupportedReport_ThenItSetsTheBitsOfInterpretationA()
    {
        // Act
        var report = ThermostatSetpointSupportedReport.Create([ThermostatSetpointSetpointType.Cooling1, ThermostatSetpointSetpointType.Furnace, ThermostatSetpointSetpointType.FullPower]);

        // Assert
        Assert.Equal(new byte[] { 0x0C, 0x08 }, report.BitMask.ToArray());
        Assert.Equal<ThermostatSetpointSetpointType>([ThermostatSetpointSetpointType.Cooling1, ThermostatSetpointSetpointType.Furnace, ThermostatSetpointSetpointType.FullPower], report.GetSupportedSetpointTypes());
    }

    [Fact]
    public void WhenAColorSwitchSupportedReportSetsBits_ThenBitNOfTheFirstByteIsComponentN()
    {
        // Act
        var report = Decode<SwitchColorSupportedReport>(0x33, 0x02, 0x1C, 0x01);

        // Assert
        Assert.Equal<SwitchColorColorComponentId>(
            [SwitchColorColorComponentId.Red, SwitchColorColorComponentId.Green, SwitchColorColorComponentId.Blue, SwitchColorColorComponentId.Index],
            report.GetSupportedColorComponents());
    }

    [Fact]
    public void WhenAHumidityControlSetpointSupportedReportSetsBits_ThenBitNIsTypeNWithoutBitZero()
    {
        // Act
        var report = Decode<HumidityControlSetpointSupportedReport>(0x64, 0x05, 0x0B);

        // Assert
        Assert.Equal<HumidityControlSetpointSetpointType>([HumidityControlSetpointSetpointType.Humidifier, HumidityControlSetpointSetpointType.Auto], report.GetSupportedSetpointTypes());
    }

    [Fact]
    public void WhenASupportedBitMaskIsLongerThanTheTypesAByteCanHold_ThenTheTypesAboveByteMaxValueAreLeftOut()
    {
        // Arrange
        var mask = Enumerable.Repeat((byte)0xFF, 40).ToArray();

        // Act
        var sensors = Decode<SensorMultilevelSupportedSensorReport>([0x31, 0x02, .. mask]).GetSupportedSensorTypes();
        var binarySensors = Decode<SensorBinarySupportedSensorReport>([0x30, 0x04, .. mask]).GetSupportedSensorTypes();
        var alarms = Decode<SensorAlarmSupportedReport>([0x9C, 0x04, 40, .. mask]).GetSupportedSensorTypes();

        // Assert
        Assert.Equal(255, sensors.Length);
        Assert.Equal(sensors.Length, sensors.Distinct().Count());
        Assert.Equal(255, binarySensors.Length);
        Assert.Equal(binarySensors.Length, binarySensors.Distinct().Count());
        Assert.Equal(256, alarms.Length);
        Assert.Equal(alarms.Length, alarms.Distinct().Count());
    }

    [Fact]
    public void WhenParsingACommandClassList_ThenTheMarkSplitsSupportedFromControlled()
    {
        // Act
        var list = ZWaveCommandClassList.Parse([0x5E, 0x25, 0xF1, 0x00, 0x86, 0xEF, 0x20]);

        // Assert
        Assert.Equal<ZWaveCommandClassId>([(ZWaveCommandClassId)0x5E, ZWaveCommandClassId.SwitchBinary, ZWaveCommandClassId.Version], list.Supported);
        Assert.Equal<ZWaveCommandClassId>([ZWaveCommandClassId.Basic], list.Controlled);
    }

    private static T Decode<T>(params byte[] frame) where T : class, IZWaveCommand
        => Assert.IsType<T>(ZWaveCommandDecoder.Decode(frame));
}
