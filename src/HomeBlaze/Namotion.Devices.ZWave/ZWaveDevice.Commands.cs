using Microsoft.Extensions.Logging;
using Namotion.Devices.ZWave.Mapping;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave;

public partial class ZWaveDevice
{
    /// <summary>Applies a command the node sent, also the reports that answer the library's Gets.</summary>
    internal void ApplyCommand(ZWaveReceivedCommand received, DateTimeOffset timestamp)
    {
        LastUpdated = timestamp;
        switch (received.Command)
        {
            case BatteryReport report:
                Battery?.Apply(report, timestamp);
                break;
            case CentralSceneNotification notification:
                ApplyCentralScene(notification, timestamp);
                break;
            default:
                if (ZWaveEndpointRouting.Resolve(_facts, received.Endpoint, received.Command.CommandClass) is { } endpoint)
                {
                    ApplyEndpointCommand(received.Command, endpoint, timestamp);
                }

                break;
        }
    }

    private void ApplyEndpointCommand(IZWaveCommand command, byte endpoint, DateTimeOffset timestamp)
    {
        switch (command)
        {
            case SwitchBinaryReport report:
                ApplySwitchBinary(report, endpoint, timestamp);
                break;
            case SwitchMultilevelReport report:
                ApplySwitchMultilevel(report, endpoint, timestamp);
                break;
            case BasicReport report:
                ApplyBasic(report, endpoint, timestamp);
                break;
            case SensorMultilevelReport report:
                ApplyMultilevelSensor(report, endpoint, timestamp);
                break;
            case MeterReport report:
                ApplyMeter(report, endpoint, timestamp);
                break;
            case NotificationReport report:
                ApplyNotification(report, endpoint, timestamp);
                break;
            case SensorAlarmReport report:
                ApplySensorAlarm(report, endpoint, timestamp);
                break;
            case SensorBinaryReport report:
                ApplyBinarySensor(report, endpoint, timestamp);
                break;
        }
    }

    private void ApplySwitchBinary(SwitchBinaryReport report, byte endpoint, DateTimeOffset timestamp)
    {
        if (Switches.GetValueOrDefault(endpoint) is { Source: ZWaveCommandClassId.SwitchBinary } binarySwitch)
        {
            binarySwitch.Apply(report.IsOn, timestamp);
        }
    }

    private void ApplySwitchMultilevel(SwitchMultilevelReport report, byte endpoint, DateTimeOffset timestamp)
    {
        if (Dimmers.GetValueOrDefault(endpoint) is { Source: ZWaveCommandClassId.SwitchMultilevel } dimmer)
        {
            dimmer.Apply(report.CurrentLevel, timestamp);
        }

        if (RollerShutters.GetValueOrDefault(endpoint) is { } rollerShutter)
        {
            rollerShutter.Apply(report, timestamp);
        }
    }

    private void ApplyBasic(BasicReport report, byte endpoint, DateTimeOffset timestamp)
    {
        if (Switches.GetValueOrDefault(endpoint) is { Source: ZWaveCommandClassId.Basic } basicSwitch)
        {
            basicSwitch.Apply(report.CurrentLevel is { } level ? level > 0 : null, timestamp);
        }

        if (Dimmers.GetValueOrDefault(endpoint) is { Source: ZWaveCommandClassId.Basic } basicDimmer)
        {
            basicDimmer.Apply(report.CurrentLevel, timestamp);
        }
    }

    private void ApplyMultilevelSensor(SensorMultilevelReport report, byte endpoint, DateTimeOffset timestamp)
    {
        if (report.Value is not { } rawValue)
        {
            return;
        }

        const ZWaveCommandClassId source = ZWaveCommandClassId.SensorMultilevel;
        // A planned rain sensor has a rain rate in the facts, and a report-defined one got a rain rate report.
        var target = ZWaveSensorMapping.ClassifyMultilevel(report.SensorType, report.Scale, hasRainRate: RainSensors.ContainsKey(endpoint));
        var value = ZWaveSensorMapping.ConvertMultilevel(target, report.Scale, rawValue);
        if (target == ZWaveSensorTarget.Humidity && value is < 0m or > 1m)
        {
            // IHumiditySensor promises a fraction from 0 to 1, so a malformed reading is dropped rather than passed on.
            _hub.Logger.LogDebug("Ignored the humidity {Humidity} % of node {NodeId}, endpoint {Endpoint}, outside 0 to 100 %.", rawValue, NodeId, endpoint);
            return;
        }

        if (target == ZWaveSensorTarget.Generic)
        {
            var name = ZWaveSensorMapping.GetMultilevelName(report.SensorType);
            if (GetOrCreate(new(ZWaveComponentKind.Sensor, endpoint, Name: name), source) is ZWaveSensor sensor)
            {
                sensor.Apply(ZWaveSensorMapping.GetMultilevelLabel(report.SensorType), value, report.ScaleDefinition?.Unit, timestamp);
            }

            return;
        }

        switch (GetOrCreate(new(ZWaveSensorMapping.GetKind(target), endpoint), source))
        {
            case ZWaveTemperatureSensor temperatureSensor:
                temperatureSensor.Apply(value, timestamp);
                break;
            case ZWaveHumiditySensor humiditySensor:
                humiditySensor.Apply(value, timestamp);
                break;
            case ZWaveLightSensor lightSensor:
                lightSensor.Apply(value, timestamp);
                break;
            case ZWaveCarbonDioxideSensor carbonDioxideSensor:
                carbonDioxideSensor.Apply(value, timestamp);
                break;
            case ZWaveRainSensor rainSensor:
                ApplyRain(rainSensor, target, value, timestamp);
                break;
        }
    }

    private void ApplyRain(ZWaveRainSensor rainSensor, ZWaveSensorTarget target, decimal value, DateTimeOffset timestamp)
    {
        if (rainSensor.LastUpdated is null)
        {
            // A report-defined rain gauge may have sent its total rain before its first rain rate made it one, as a
            // generic entry that the rain sensor replaces now.
            RemoveGenericEntry(new(ZWaveComponentKind.Sensor, (byte)rainSensor.Endpoint, Name: ZWaveSensorMapping.GetMultilevelName(SensorMultilevelSensorType.GeneralPurposeValue)));
        }

        if (target == ZWaveSensorTarget.RainRate)
        {
            rainSensor.ApplyRainRate(value, timestamp);
        }
        else
        {
            rainSensor.ApplyTotalRain(value, timestamp);
        }
    }

    private void RemoveGenericEntry(ZWaveComponentKey key)
    {
        if (Sensors.TryGetValue(key.EntryName, out var sensor))
        {
            var sensors = new Dictionary<string, ZWaveSensor>(Sensors);
            sensors.Remove(key.EntryName);
            Sensors = sensors;
            sensor.Dispose();
        }
    }

    private void ApplyMeter(MeterReport report, byte endpoint, DateTimeOffset timestamp)
    {
        if (report.Value is not { } value)
        {
            return;
        }

        var target = ZWaveSensorMapping.ClassifyMeter(report.MeterType, report.Scale);
        if (target != ZWaveMeterTarget.Generic)
        {
            if (GetOrCreate(new(ZWaveComponentKind.Meter, endpoint), ZWaveCommandClassId.Meter) is ZWaveMeter meter)
            {
                meter.Apply(target, report.RateType, value, timestamp);
            }

            return;
        }

        var name = ZWaveSensorMapping.GetMeterName(report.MeterType, report.Scale);
        if (GetOrCreate(new(ZWaveComponentKind.Sensor, endpoint, Name: name), ZWaveCommandClassId.Meter) is ZWaveSensor sensor)
        {
            // The label depends only on the entry's key, and building it allocates, so it is built for the first reading.
            sensor.Apply(sensor.SensorType ?? ZWaveSensorMapping.GetMeterLabel(report.MeterType, report.Scale), value, report.ScaleDefinition?.Unit, timestamp);
        }
    }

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
            // As for a meter entry, the label is built for the first reading only.
            sensor.Apply(sensor.SensorType ?? $"Binary sensor {ZWaveNotificationMapping.GetBinarySensorTypeName(report.SensorType)}", isDetected ? 1m : 0m, null, timestamp);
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
            GetOrCreateWhenSet(new(ZWaveComponentKind.SmokeSensor, endpoint), source, isSmokeDetected) is ZWaveSmokeSensor smokeSensor)
        {
            smokeSensor.Apply(isSmokeDetected, timestamp);
        }

        if (effect.IsCarbonMonoxideDetected is { } isCarbonMonoxideDetected &&
            GetOrCreateWhenSet(new(ZWaveComponentKind.CarbonMonoxideSensor, endpoint), source, isCarbonMonoxideDetected) is ZWaveCarbonMonoxideSensor carbonMonoxideSensor)
        {
            carbonMonoxideSensor.Apply(isCarbonMonoxideDetected, timestamp);
        }

        if (effect.IsLeakDetected is { } isLeakDetected &&
            GetOrCreateWhenSet(new(ZWaveComponentKind.WaterLeakSensor, endpoint), source, isLeakDetected) is ZWaveWaterLeakSensor waterLeakSensor)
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
            GetOrCreateWhenSet(new(ZWaveComponentKind.PresenceSensor, endpoint), source, isPresent) is ZWavePresenceSensor presenceSensor)
        {
            presenceSensor.Apply(isPresent, timestamp);
        }

        if (effect.IsTampered is { } isTampered &&
            GetOrCreateWhenSet(new(ZWaveComponentKind.Tamper, 0), source, isTampered) is ZWaveTamperSensor tamperSensor)
        {
            tamperSensor.Apply(isTampered, timestamp);
        }
    }
}
