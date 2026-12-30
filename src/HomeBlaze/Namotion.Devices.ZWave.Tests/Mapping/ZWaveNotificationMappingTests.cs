using HomeBlaze.Abstractions.Sensors;
using Namotion.Devices.ZWave.Mapping;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave.Tests.Mapping;

public class ZWaveNotificationMappingTests
{
    [Theory]
    [InlineData(NotificationType.Smoke, 1)]
    [InlineData(NotificationType.Smoke, 2)]
    public void WhenSmokeIsDetected_ThenSmokeIsTrue(NotificationType type, byte notificationEvent)
    {
        // Act
        var effect = ZWaveNotificationMapping.Interpret(Notification(type, notificationEvent));

        // Assert
        Assert.Equal(new ZWaveNotificationEffect(IsSmokeDetected: true), effect);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(6)]
    [InlineData(4)]
    public void WhenASmokeTestSilenceOrMaintenanceEventArrives_ThenNothingChanges(byte notificationEvent)
    {
        // Act
        var effect = ZWaveNotificationMapping.Interpret(Notification(NotificationType.Smoke, notificationEvent));

        // Assert
        Assert.True(effect.IsEmpty);
    }

    [Fact]
    public void WhenTheSmokeSensorStateBecomesIdle_ThenSmokeIsFalse()
    {
        // Act
        var effect = ZWaveNotificationMapping.Interpret(Notification(NotificationType.Smoke, 0, 2));

        // Assert
        Assert.Equal(new ZWaveNotificationEffect(IsSmokeDetected: false), effect);
    }

    [Fact]
    public void WhenOnlyTheSmokeAlarmTestBecomesIdle_ThenNothingChanges()
    {
        // Act
        var effect = ZWaveNotificationMapping.Interpret(Notification(NotificationType.Smoke, 0, 3));

        // Assert
        Assert.True(effect.IsEmpty);
    }

    [Fact]
    public void WhenCarbonMonoxideAndWaterAreDetected_ThenTheirSensorsAreTrue()
    {
        // Act & Assert
        Assert.Equal(new ZWaveNotificationEffect(IsCarbonMonoxideDetected: true), ZWaveNotificationMapping.Interpret(Notification(NotificationType.Co, 2)));
        Assert.Equal(new ZWaveNotificationEffect(IsLeakDetected: true), ZWaveNotificationMapping.Interpret(Notification(NotificationType.Water, 1)));
    }

    [Theory]
    [InlineData(0x16, DoorState.Open)]
    [InlineData(0x17, DoorState.Closed)]
    public void WhenAccessControlReportsTheDoorState_ThenOpenAndClosedReplaceEachOther(byte notificationEvent, DoorState expected)
    {
        // Act
        var effect = ZWaveNotificationMapping.Interpret(Notification(NotificationType.AccessControl, notificationEvent));

        // Assert
        Assert.Equal(new ZWaveNotificationEffect(DoorState: expected), effect);
    }

    [Theory]
    [InlineData(7)]
    [InlineData(8)]
    public void WhenHomeSecurityReportsMotion_ThenPresenceIsTrue(byte notificationEvent)
    {
        // Act
        var effect = ZWaveNotificationMapping.Interpret(Notification(NotificationType.HomeSecurity, notificationEvent));

        // Assert
        Assert.Equal(new ZWaveNotificationEffect(IsPresent: true), effect);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(9)]
    public void WhenHomeSecurityReportsTampering_ThenTamperIsTrue(byte notificationEvent)
    {
        // Act
        var effect = ZWaveNotificationMapping.Interpret(Notification(NotificationType.HomeSecurity, notificationEvent));

        // Assert
        Assert.Equal(new ZWaveNotificationEffect(IsTampered: true), effect);
    }

    [Fact]
    public void WhenTheMotionStateBecomesIdle_ThenOnlyPresenceIsCleared()
    {
        // Act
        var effect = ZWaveNotificationMapping.Interpret(Notification(NotificationType.HomeSecurity, 0, 8));

        // Assert
        Assert.Equal(new ZWaveNotificationEffect(IsPresent: false), effect);
    }

    [Fact]
    public void WhenHomeSecurityBecomesIdleAsAWhole_ThenPresenceAndTamperAreCleared()
    {
        // Act
        var effect = ZWaveNotificationMapping.Interpret(Notification(NotificationType.HomeSecurity, 0));

        // Assert
        Assert.Equal(new ZWaveNotificationEffect(IsPresent: false, IsTampered: false) { IsAmbiguous = true }, effect);
    }

    [Fact]
    public void WhenNoNotificationIsPending_ThenTheTypeIsIdle()
    {
        // Act
        var effect = ZWaveNotificationMapping.Interpret(Notification(NotificationType.Water, 0xFE));

        // Assert
        Assert.Equal(new ZWaveNotificationEffect(IsLeakDetected: false), effect);
    }

    [Fact]
    public void WhenAVersion1AlarmArrives_ThenItHasNoEffectAndIsNamedAfterItsType()
    {
        // Arrange
        var report = new NotificationReport { V1AlarmType = 12, V1AlarmLevel = 0xFF };

        // Act & Assert
        Assert.True(ZWaveNotificationMapping.Interpret(report).IsEmpty);
        Assert.Equal("Alarm12", ZWaveNotificationMapping.GetNotificationName(report));
        Assert.Equal("HomeSecurity", ZWaveNotificationMapping.GetNotificationName(Notification(NotificationType.HomeSecurity, 8)));
    }

    [Theory]
    [InlineData(1, true, true, null, null)]
    [InlineData(2, true, null, true, null)]
    [InlineData(5, false, null, null, false)]
    public void WhenASensorAlarmArrives_ThenSmokeCarbonMonoxideAndWaterMap(byte sensorType, bool isAlarm, bool? smoke, bool? carbonMonoxide, bool? leak)
    {
        // Arrange
        var report = new SensorAlarmReport { SourceNodeId = 20, SensorType = sensorType, SensorState = isAlarm ? (byte)0xFF : (byte)0, Seconds = 0 };

        // Act
        var effect = ZWaveNotificationMapping.InterpretSensorAlarm(report);

        // Assert
        Assert.Equal(new ZWaveNotificationEffect(IsSmokeDetected: smoke, IsCarbonMonoxideDetected: carbonMonoxide, IsLeakDetected: leak), effect);
    }

    [Fact]
    public void WhenAnUnmappedSensorAlarmArrives_ThenItHasNoEffectAndANotificationName()
    {
        // Arrange
        var report = new SensorAlarmReport { SourceNodeId = 20, SensorType = 4, SensorState = 0xFF, Seconds = 0 };

        // Act & Assert
        Assert.True(ZWaveNotificationMapping.InterpretSensorAlarm(report).IsEmpty);
        Assert.Equal("SensorAlarmHeat", ZWaveNotificationMapping.GetSensorAlarmName(4));
    }

    [Theory]
    [InlineData(10, true, DoorState.Open)]
    [InlineData(10, false, DoorState.Closed)]
    public void WhenADoorBinarySensorReports_ThenDetectedIsOpen(byte sensorType, bool isDetected, DoorState expected)
    {
        // Act
        var effect = ZWaveNotificationMapping.InterpretBinarySensor(sensorType, isDetected);

        // Assert
        Assert.Equal(new ZWaveNotificationEffect(DoorState: expected), effect);
    }

    [Fact]
    public void WhenOtherBinarySensorsReport_ThenMotionTamperAndLeakMapAndTheRestIsGeneric()
    {
        // Act & Assert
        Assert.Equal(new ZWaveNotificationEffect(IsPresent: true), ZWaveNotificationMapping.InterpretBinarySensor(12, true));
        Assert.Equal(new ZWaveNotificationEffect(IsTampered: false), ZWaveNotificationMapping.InterpretBinarySensor(8, false));
        Assert.Equal(new ZWaveNotificationEffect(IsLeakDetected: true), ZWaveNotificationMapping.InterpretBinarySensor(6, true));
        Assert.True(ZWaveNotificationMapping.InterpretBinarySensor(7, true).IsEmpty);
        Assert.Equal("BinaryFreeze", ZWaveNotificationMapping.GetBinarySensorName(7));
        Assert.Equal("BinarySensor", ZWaveNotificationMapping.GetBinarySensorName(null));
    }

    [Fact]
    public void WhenSupportedEventsArePlanned_ThenEachMappedStateGetsItsKind()
    {
        // Act & Assert
        Assert.Equal(new[] { ZWaveComponentKind.SmokeSensor }, ZWaveNotificationMapping.GetKinds(NotificationType.Smoke, [1, 2, 3]));
        Assert.Empty(ZWaveNotificationMapping.GetKinds(NotificationType.Smoke, [3]));
        Assert.Equal(new[] { ZWaveComponentKind.DoorSensor }, ZWaveNotificationMapping.GetKinds(NotificationType.AccessControl, [0x16, 0x17]));
        Assert.Equal(new[] { ZWaveComponentKind.PresenceSensor, ZWaveComponentKind.Tamper }, ZWaveNotificationMapping.GetKinds(NotificationType.HomeSecurity, [3, 8]));
    }

    private static NotificationReport Notification(NotificationType type, byte notificationEvent, params byte[] parameter) => new()
    {
        V1AlarmType = 0,
        V1AlarmLevel = 0,
        NotificationStatus = NotificationStatus.On,
        NotificationType = type,
        Event = notificationEvent,
        EventParameter = parameter.Length > 0 ? parameter : null
    };
}
