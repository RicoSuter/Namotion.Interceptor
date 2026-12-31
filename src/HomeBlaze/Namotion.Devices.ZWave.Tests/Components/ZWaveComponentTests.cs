using HomeBlaze.Abstractions.Devices.Covers;
using HomeBlaze.Abstractions.Sensors;
using Namotion.Devices.ZWave.Mapping;
using Namotion.Devices.ZWave.Tests.Testing;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave.Tests.Components;

public class ZWaveComponentTests
{
    private static readonly DateTimeOffset Timestamp = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void WhenASwitchGetsAState_ThenIsOnAndLastUpdatedAreSet()
    {
        // Arrange
        var component = new ZWaveSwitch(TestDevices.CreateDevice(), new(ZWaveComponentKind.Switch, 2), ZWaveCommandClassId.SwitchBinary);

        // Act
        component.Apply(new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.On }.IsOn, Timestamp);

        // Assert
        Assert.True(component.IsOn);
        Assert.Equal(Timestamp, component.LastUpdated);
        Assert.Equal("Switch 2", component.Title);
    }

    [Fact]
    public void WhenASwitchStateIsUnknown_ThenIsOnIsNull()
    {
        // Arrange
        var component = new ZWaveSwitch(TestDevices.CreateDevice(), new(ZWaveComponentKind.Switch, 0), ZWaveCommandClassId.SwitchBinary);

        // Act
        component.Apply(new SwitchBinaryReport { CurrentValue = SwitchBinaryCurrentValue.Unknown }.IsOn, Timestamp);

        // Assert
        Assert.Null(component.IsOn);
        Assert.Equal("Switch", component.Title);
    }

    [Fact]
    public void WhenADimmerGetsALevelAboveZero_ThenBrightnessFollowsItAndItIsOn()
    {
        // Arrange
        var component = new ZWaveDimmer(TestDevices.CreateDevice(), new(ZWaveComponentKind.Dimmer, 0), ZWaveCommandClassId.SwitchMultilevel);

        // Act
        component.Apply(50, Timestamp);

        // Assert
        Assert.Equal(0.5051m, component.Brightness);
        Assert.True(component.IsOn);
    }

    [Fact]
    public void WhenADimmerTurnsOff_ThenBrightnessKeepsTheLevelItTurnsOnAt()
    {
        // Arrange
        var component = new ZWaveDimmer(TestDevices.CreateDevice(), new(ZWaveComponentKind.Dimmer, 0), ZWaveCommandClassId.SwitchMultilevel);
        component.Apply(50, Timestamp);

        // Act
        component.Apply(0, Timestamp);

        // Assert
        Assert.Equal(0.5051m, component.Brightness);
        Assert.False(component.IsOn);
    }

    [Fact]
    public void WhenADimmerIsOffWithoutAnEarlierLevel_ThenBrightnessIsNull()
    {
        // Arrange
        var component = new ZWaveDimmer(TestDevices.CreateDevice(), new(ZWaveComponentKind.Dimmer, 0), ZWaveCommandClassId.SwitchMultilevel);

        // Act
        component.Apply(0, Timestamp);

        // Assert
        Assert.Null(component.Brightness);
        Assert.False(component.IsOn);
    }

    [Fact]
    public void WhenADimmerLevelIsUnknown_ThenBrightnessAndIsOnAreNull()
    {
        // Arrange
        var component = new ZWaveDimmer(TestDevices.CreateDevice(), new(ZWaveComponentKind.Dimmer, 0), ZWaveCommandClassId.SwitchMultilevel);
        component.Apply(50, Timestamp);

        // Act
        component.Apply(new SwitchMultilevelReport { CurrentValue = 0xFE }.CurrentLevel, Timestamp);

        // Assert
        Assert.Null(component.Brightness);
        Assert.Null(component.IsOn);
    }

    [Fact]
    public void WhenARollerShutterReportHasNoTarget_ThenOnlyThePositionIsKnown()
    {
        // Arrange
        var component = new ZWaveRollerShutter(TestDevices.CreateDevice(), new(ZWaveComponentKind.RollerShutter, 0), ZWaveCommandClassId.SwitchMultilevel);

        // Act
        component.Apply(new SwitchMultilevelReport { CurrentValue = 0 }, Timestamp);

        // Assert
        Assert.Equal(1m, component.Position);
        Assert.Null(component.IsMoving);
        Assert.Null(component.ShutterState);
    }

    [Theory]
    [InlineData((byte)20, (byte)99, (byte)5, true, RollerShutterState.Opening)]
    [InlineData((byte)80, (byte)0, (byte)5, true, RollerShutterState.Closing)]
    [InlineData((byte)40, (byte)40, (byte)0, false, RollerShutterState.PartiallyOpen)]
    [InlineData((byte)99, (byte)99, (byte)0, false, RollerShutterState.Open)]
    [InlineData((byte)0, (byte)0, (byte)0, false, RollerShutterState.Closed)]
    public void WhenARollerShutterReportHasATargetAndDuration_ThenMovementAndStateFollowThem(byte current, byte target, byte duration, bool isMoving, RollerShutterState state)
    {
        // Arrange
        var component = new ZWaveRollerShutter(TestDevices.CreateDevice(), new(ZWaveComponentKind.RollerShutter, 0), ZWaveCommandClassId.SwitchMultilevel);

        // Act
        component.Apply(new SwitchMultilevelReport { CurrentValue = current, TargetValue = target, Duration = duration }, Timestamp);

        // Assert
        Assert.Equal(isMoving, component.IsMoving);
        Assert.Equal(state, component.ShutterState);
    }

    [Fact]
    public void WhenAMeterGetsEnergyAndPower_ThenImportExportAndTheSignFollowTheRateType()
    {
        // Arrange
        var component = new ZWaveMeter(TestDevices.CreateDevice(), new(ZWaveComponentKind.Meter, 0), ZWaveCommandClassId.Meter);

        // Act
        component.Apply(ZWaveMeterTarget.Energy, MeterReportRateType.Import, 1.5m, Timestamp);
        component.Apply(ZWaveMeterTarget.Energy, MeterReportRateType.Export, 0.25m, Timestamp);
        component.Apply(ZWaveMeterTarget.Power, MeterReportRateType.Export, 10m, Timestamp);

        // Assert
        Assert.Equal(1500m, component.TotalImportedEnergy);
        Assert.Equal(250m, component.TotalExportedEnergy);
        Assert.Equal(-10m, component.MeasuredPower);
    }

    [Fact]
    public void WhenAMeterReportsOnlyTheActiveDirection_ThenTheMeasuredPowerFollowsIt()
    {
        // Arrange
        var component = new ZWaveMeter(TestDevices.CreateDevice(), new(ZWaveComponentKind.Meter, 0), ZWaveCommandClassId.Meter);

        // Act
        component.Apply(ZWaveMeterTarget.Power, MeterReportRateType.Import, 100m, Timestamp);
        var afterImport = component.MeasuredPower;
        component.Apply(ZWaveMeterTarget.Power, MeterReportRateType.Export, 300m, Timestamp);
        var afterExport = component.MeasuredPower;
        component.Apply(ZWaveMeterTarget.Power, MeterReportRateType.Import, 120m, Timestamp);

        // Assert
        Assert.Equal(100m, afterImport);
        Assert.Equal(-300m, afterExport);
        Assert.Equal(120m, component.MeasuredPower);
    }

    [Fact]
    public void WhenAMeterReportsBothDirections_ThenTheMeasuredPowerDoesNotFlipBetweenThem()
    {
        // Arrange
        var component = new ZWaveMeter(TestDevices.CreateDevice(), new(ZWaveComponentKind.Meter, 0), ZWaveCommandClassId.Meter);

        // Act
        component.Apply(ZWaveMeterTarget.Power, MeterReportRateType.Import, 500m, Timestamp);
        component.Apply(ZWaveMeterTarget.Power, MeterReportRateType.Export, 0m, Timestamp);
        var whileImporting = component.MeasuredPower;
        component.Apply(ZWaveMeterTarget.Power, MeterReportRateType.Export, 300m, Timestamp);
        component.Apply(ZWaveMeterTarget.Power, MeterReportRateType.Import, 0m, Timestamp);

        // Assert
        Assert.Equal(500m, whileImporting);
        Assert.Equal(-300m, component.MeasuredPower);
    }

    [Theory]
    [InlineData((byte)MeterReportRateType.Import)]
    [InlineData((byte)0)]
    public void WhenAMeterReportsOnlyImportOrNoRateType_ThenTheMeasuredPowerIsTheLastReading(byte rateType)
    {
        // Arrange
        var component = new ZWaveMeter(TestDevices.CreateDevice(), new(ZWaveComponentKind.Meter, 0), ZWaveCommandClassId.Meter);

        // Act
        component.Apply(ZWaveMeterTarget.Power, (MeterReportRateType)rateType, 100m, Timestamp);
        component.Apply(ZWaveMeterTarget.Power, (MeterReportRateType)rateType, 42m, Timestamp);

        // Assert
        Assert.Equal(42m, component.MeasuredPower);
    }

    [Fact]
    public void WhenAnUnspecifiedRateTypeReportsEnergy_ThenItIsImported()
    {
        // Arrange
        var component = new ZWaveMeter(TestDevices.CreateDevice(), new(ZWaveComponentKind.Meter, 0), ZWaveCommandClassId.Meter);

        // Act
        component.Apply(ZWaveMeterTarget.Energy, 0, 2m, Timestamp);

        // Assert
        Assert.Equal(2000m, component.TotalImportedEnergy);
    }

    [Theory]
    [InlineData((byte)87, 0.87, false)]
    [InlineData((byte)10, 0.1, true)]
    [InlineData((byte)0xFF, null, true)]
    public void WhenABatteryReportArrives_ThenLevelAndLowFollowIt(byte level, double? expectedLevel, bool isLow)
    {
        // Arrange
        var component = new ZWaveBattery(TestDevices.CreateDevice(), new(ZWaveComponentKind.Battery, 0), ZWaveCommandClassId.Battery);

        // Act
        component.Apply(new BatteryReport { BatteryLevel = level }, Timestamp);

        // Assert
        Assert.Equal(expectedLevel is { } value ? (decimal)value : null, component.BatteryLevel);
        Assert.Equal(isLow, component.IsBatteryLow);
    }

    [Fact]
    public void WhenARainSensorGetsARateAndATotal_ThenIsRainingFollowsTheRate()
    {
        // Arrange
        var component = new ZWaveRainSensor(TestDevices.CreateDevice(), new(ZWaveComponentKind.RainSensor, 0), ZWaveCommandClassId.SensorMultilevel);

        // Act
        component.ApplyRainRate(0m, Timestamp);
        var isRainingAtZero = component.IsRaining;
        component.ApplyRainRate(1.2m, Timestamp);
        component.ApplyTotalRain(12.5m, Timestamp);

        // Assert
        Assert.False(isRainingAtZero);
        Assert.True(component.IsRaining);
        Assert.Equal(1.2m, component.RainRate);
        Assert.Equal(12.5m, component.TotalRain);
    }

    [Fact]
    public void WhenMeasurementsArrive_ThenEachSensorHoldsItsValue()
    {
        // Arrange
        var device = TestDevices.CreateDevice();
        var temperature = new ZWaveTemperatureSensor(device, new(ZWaveComponentKind.TemperatureSensor, 0), ZWaveCommandClassId.SensorMultilevel);
        var humidity = new ZWaveHumiditySensor(device, new(ZWaveComponentKind.HumiditySensor, 0), ZWaveCommandClassId.SensorMultilevel);
        var light = new ZWaveLightSensor(device, new(ZWaveComponentKind.LightSensor, 0), ZWaveCommandClassId.SensorMultilevel);
        var carbonDioxide = new ZWaveCarbonDioxideSensor(device, new(ZWaveComponentKind.CarbonDioxideSensor, 0), ZWaveCommandClassId.SensorMultilevel);

        // Act
        temperature.Apply(21.5m, Timestamp);
        humidity.Apply(0.45m, Timestamp);
        light.Apply(320m, Timestamp);
        carbonDioxide.Apply(612m, Timestamp);

        // Assert
        Assert.Equal(21.5m, temperature.Temperature);
        Assert.Equal(0.45m, humidity.Humidity);
        Assert.Equal(320m, light.Illuminance);
        Assert.Equal(612m, carbonDioxide.CarbonDioxide);
    }

    [Fact]
    public void WhenBinaryStatesArrive_ThenEachSensorHoldsItsState()
    {
        // Arrange
        var device = TestDevices.CreateDevice();
        var door = new ZWaveDoorSensor(device, new(ZWaveComponentKind.DoorSensor, 0), ZWaveCommandClassId.Notification);
        var presence = new ZWavePresenceSensor(device, new(ZWaveComponentKind.PresenceSensor, 0), ZWaveCommandClassId.Notification);
        var leak = new ZWaveWaterLeakSensor(device, new(ZWaveComponentKind.WaterLeakSensor, 0), ZWaveCommandClassId.Notification);
        var smoke = new ZWaveSmokeSensor(device, new(ZWaveComponentKind.SmokeSensor, 0), ZWaveCommandClassId.Notification);
        var carbonMonoxide = new ZWaveCarbonMonoxideSensor(device, new(ZWaveComponentKind.CarbonMonoxideSensor, 0), ZWaveCommandClassId.Notification);

        // Act
        door.Apply(DoorState.Open, Timestamp);
        presence.Apply(true, Timestamp);
        leak.Apply(false, Timestamp);
        smoke.Apply(true, Timestamp);
        carbonMonoxide.Apply(false, Timestamp);

        // Assert
        Assert.Equal(DoorState.Open, door.DoorState);
        Assert.True(presence.IsPresent);
        Assert.False(leak.IsLeakDetected);
        Assert.True(smoke.IsSmokeDetected);
        Assert.False(carbonMonoxide.IsCarbonMonoxideDetected);
    }

    [Fact]
    public void WhenANotificationArrives_ThenTheGenericEntryShowsTypeEventAndStatus()
    {
        // Arrange
        var component = new ZWaveNotification(TestDevices.CreateDevice(), new(ZWaveComponentKind.Notification, 0, Name: "AccessControl"), ZWaveCommandClassId.Notification);

        // Act
        component.Apply(new NotificationReport { V1AlarmType = 0, V1AlarmLevel = 0, NotificationStatus = NotificationStatus.On, NotificationType = NotificationType.AccessControl, Event = 0x16 }, Timestamp);

        // Assert
        Assert.Equal("Access Control", component.NotificationType);
        Assert.Equal(0x16, component.Event);
        Assert.Equal("Window/door is open", component.EventLabel);
        Assert.Equal(0xFF, component.Status);
    }

    [Fact]
    public void WhenAVersion1AlarmArrives_ThenTheGenericEntryShowsItsTypeAndLevel()
    {
        // Arrange
        var component = new ZWaveNotification(TestDevices.CreateDevice(), new(ZWaveComponentKind.Notification, 0, Name: "Alarm12"), ZWaveCommandClassId.Notification);

        // Act
        component.Apply(new NotificationReport { V1AlarmType = 12, V1AlarmLevel = 3 }, Timestamp);

        // Assert
        Assert.Equal("Alarm 12", component.NotificationType);
        Assert.Null(component.Event);
        Assert.Equal(3, component.Status);
    }

    [Fact]
    public void WhenASensorAlarmArrives_ThenTheGenericEntryShowsTheAlarm()
    {
        // Arrange
        var component = new ZWaveNotification(TestDevices.CreateDevice(), new(ZWaveComponentKind.Notification, 0, Name: "SensorAlarmHeat"), ZWaveCommandClassId.SensorAlarm);

        // Act
        component.Apply(new SensorAlarmReport { SourceNodeId = 20, SensorType = 4, SensorState = 0xFF, Seconds = 0 }, Timestamp);

        // Assert
        Assert.Equal("Sensor alarm Heat", component.NotificationType);
        Assert.Equal("Alarm", component.EventLabel);
        Assert.Equal(0xFF, component.Status);
    }

    [Fact]
    public void WhenAValueGetsAReading_ThenItKeepsLabelValueTextAndUnit()
    {
        // Arrange
        var component = new ZWaveValue(TestDevices.CreateDevice(), new(ZWaveComponentKind.Value, 0, Name: "Voltage"), ZWaveCommandClassId.SensorMultilevel);

        // Act
        component.Apply("Voltage", 230.1m, null, "V", Timestamp);

        // Assert
        Assert.Equal("Voltage", component.Label);
        Assert.Equal(230.1m, component.Value);
        Assert.Null(component.Text);
        Assert.Equal("V", component.Unit);
        Assert.Equal("Voltage", component.Title);
        Assert.Equal("Sensors", component.IconName);
    }
}
