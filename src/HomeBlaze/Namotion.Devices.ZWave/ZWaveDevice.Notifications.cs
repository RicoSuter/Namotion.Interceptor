using Namotion.Devices.ZWave.Mapping;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave;

public partial class ZWaveDevice
{
    private void ApplyNotification(NotificationReport report, byte endpoint, DateTimeOffset timestamp)
    {
        ApplyEffect(ZWaveNotificationMapping.Interpret(report), endpoint, ZWaveCommandClassId.Notification, timestamp);
        var name = ZWaveNotificationMapping.GetNotificationName(report);
        if (GetOrCreate(new(ZWaveComponentKind.Notification, endpoint, Name: name), ZWaveCommandClassId.Notification) is ZWaveNotification notification)
        {
            notification.Apply(report, timestamp);
        }
    }

    private void ApplySensorAlarm(SensorAlarmReport report, byte endpoint, DateTimeOffset timestamp)
    {
        var effect = ZWaveNotificationMapping.InterpretSensorAlarm(report);
        if (!effect.IsEmpty)
        {
            ApplyEffect(effect, endpoint, ZWaveCommandClassId.SensorAlarm, timestamp);
            return;
        }

        var name = ZWaveNotificationMapping.GetSensorAlarmName(report.SensorType);
        if (GetOrCreate(new(ZWaveComponentKind.Notification, endpoint, Name: name), ZWaveCommandClassId.SensorAlarm) is ZWaveNotification notification)
        {
            notification.Apply(report, timestamp);
        }
    }

    private void ApplyBinarySensor(SensorBinaryReport report, byte endpoint, DateTimeOffset timestamp)
    {
        var effect = ZWaveNotificationMapping.InterpretBinarySensor(report.SensorType, report.IsDetected);
        if (!effect.IsEmpty)
        {
            ApplyEffect(effect, endpoint, ZWaveCommandClassId.SensorBinary, timestamp);
            return;
        }

        if (report.IsDetected is not { } isDetected)
        {
            return;
        }

        var name = ZWaveNotificationMapping.GetBinarySensorName(report.SensorType);
        if (GetOrCreate(new(ZWaveComponentKind.Sensor, endpoint, Name: name), ZWaveCommandClassId.SensorBinary) is ZWaveSensor sensor)
        {
            sensor.Apply($"Binary sensor {name["Binary".Length..]}", isDetected ? 1m : 0m, null, timestamp);
        }
    }

    private void ApplyCentralScene(CentralSceneNotification notification, DateTimeOffset timestamp)
    {
        // A node sends a notification it got no acknowledgement for again with the same sequence number.
        if (_lastSceneSequenceNumber == notification.SequenceNumber)
        {
            return;
        }

        _lastSceneSequenceNumber = notification.SequenceNumber;
        if (GetOrCreate(new(ZWaveComponentKind.Button, 0, Scene: notification.SceneNumber), ZWaveCommandClassId.CentralScene) is ZWaveButton button)
        {
            button.Apply(notification, timestamp);
        }
    }

    private void ApplyEffect(ZWaveNotificationEffect effect, byte endpoint, ZWaveCommandClassId source, DateTimeOffset timestamp)
    {
        ApplyAlarmEffect(effect, endpoint, source, timestamp);
        ApplyStateEffect(effect, endpoint, source, timestamp);
    }

    private void ApplyAlarmEffect(ZWaveNotificationEffect effect, byte endpoint, ZWaveCommandClassId source, DateTimeOffset timestamp)
    {
        if (effect.IsSmokeDetected is { } isSmokeDetected &&
            GetOrCreate(new(ZWaveComponentKind.SmokeSensor, endpoint), source) is ZWaveSmokeSensor smokeSensor)
        {
            smokeSensor.Apply(isSmokeDetected, timestamp);
        }

        if (effect.IsCarbonMonoxideDetected is { } isCarbonMonoxideDetected &&
            GetOrCreate(new(ZWaveComponentKind.CarbonMonoxideSensor, endpoint), source) is ZWaveCarbonMonoxideSensor carbonMonoxideSensor)
        {
            carbonMonoxideSensor.Apply(isCarbonMonoxideDetected, timestamp);
        }

        if (effect.IsLeakDetected is { } isLeakDetected &&
            GetOrCreate(new(ZWaveComponentKind.WaterLeakSensor, endpoint), source) is ZWaveWaterLeakSensor waterLeakSensor)
        {
            waterLeakSensor.Apply(isLeakDetected, timestamp);
        }
    }

    private void ApplyStateEffect(ZWaveNotificationEffect effect, byte endpoint, ZWaveCommandClassId source, DateTimeOffset timestamp)
    {
        if (effect.DoorState is { } doorState &&
            GetOrCreate(new(ZWaveComponentKind.DoorSensor, endpoint), source) is ZWaveDoorSensor doorSensor)
        {
            doorSensor.Apply(doorState, timestamp);
        }

        if (effect.IsPresent is { } isPresent &&
            GetOrCreate(new(ZWaveComponentKind.PresenceSensor, endpoint), source) is ZWavePresenceSensor presenceSensor)
        {
            presenceSensor.Apply(isPresent, timestamp);
        }

        if (effect.IsTampered is { } isTampered &&
            GetOrCreate(new(ZWaveComponentKind.Tamper, 0), source) is ZWaveTamperSensor tamperSensor)
        {
            tamperSensor.Apply(isTampered, timestamp);
        }
    }
}
