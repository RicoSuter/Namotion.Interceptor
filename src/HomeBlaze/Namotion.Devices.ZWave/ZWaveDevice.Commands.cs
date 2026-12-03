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
            case IZWaveValueReport report:
                ApplyValueReport(report, endpoint, timestamp);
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
            if (GetOrCreate(new(ZWaveComponentKind.Value, endpoint, Name: name), source) is ZWaveValue entry)
            {
                entry.Apply(ZWaveSensorMapping.GetMultilevelLabel(report.SensorType), value, null, report.ScaleDefinition?.Unit, timestamp);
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
                if (rainSensor.LastUpdated is null)
                {
                    // A report-defined rain gauge may have sent its total rain before it had a rain sensor, which its first
                    // rain rate creates or a reinterview plans, as a generic entry that the rain sensor replaces now.
                    ZWaveComponentSlots.Remove(this, new(ZWaveComponentKind.Value, endpoint, Name: ZWaveSensorMapping.GetMultilevelName(SensorMultilevelSensorType.GeneralPurposeValue)))?.Dispose();
                }

                ApplyRain(rainSensor, target, value, timestamp);
                break;
        }
    }

    private static void ApplyRain(ZWaveRainSensor rainSensor, ZWaveSensorTarget target, decimal value, DateTimeOffset timestamp)
    {
        if (target == ZWaveSensorTarget.RainRate)
        {
            rainSensor.ApplyRainRate(value, timestamp);
        }
        else
        {
            rainSensor.ApplyTotalRain(value, timestamp);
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
        if (GetOrCreate(new(ZWaveComponentKind.Value, endpoint, Name: name), ZWaveCommandClassId.Meter) is ZWaveValue entry)
        {
            // The label depends only on the entry's key, and building it allocates, so it is built for the first reading.
            entry.Apply(entry.Label ?? ZWaveSensorMapping.GetMeterLabel(report.MeterType, report.Scale), value, null, report.ScaleDefinition?.Unit, timestamp);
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
        if (GetOrCreate(new(ZWaveComponentKind.Value, endpoint, Name: name), ZWaveCommandClassId.SensorBinary) is ZWaveValue entry)
        {
            // As for a meter entry, the label is built for the first reading only.
            entry.Apply(entry.Label ?? $"Binary sensor {ZWaveNotificationMapping.GetBinarySensorTypeName(report.SensorType)}", isDetected ? 1m : 0m, null, null, timestamp);
        }
    }

    // Each value besides the keys updates its entry, which the first value with its name creates. A value without a number
    // and a text, of a field the report lacks, changes nothing.
    private void ApplyValueReport(IZWaveValueReport report, byte endpoint, DateTimeOffset timestamp)
    {
        var values = report.GetValues();
        var reportName = ZWaveValueNames.GetReportName(report.Label, values);
        var valueCount = ZWaveValueNames.CountValues(values);
        foreach (var value in values)
        {
            if (!value.IsKey && value is not { Number: null, Text: null })
            {
                ApplyReportValue(report, value, new(ZWaveComponentKind.Value, endpoint, Name: ZWaveValueNames.GetValueName(reportName, value, valueCount)), timestamp);
            }
        }
    }

    // An entry of the name that holds another value keeps it, and this value is dropped.
    private void ApplyReportValue(IZWaveValueReport report, ZWaveReportValue value, ZWaveComponentKey key, DateTimeOffset timestamp)
    {
        var origin = new ZWaveValueOrigin(report.CommandClass, report.Command, value.Name);
        switch (ZWaveComponentSlots.Get(this, key))
        {
            case ZWaveValue { Origin: { } existing } entry when existing == origin:
                entry.Apply(key.Name!, value.Number, value.Text, value.Unit, timestamp);
                break;
            case null:
                if (GetOrCreate(key, report.CommandClass) is ZWaveValue created)
                {
                    created.Origin = origin;
                    created.Apply(key.Name!, value.Number, value.Text, value.Unit, timestamp);
                }

                break;
            default:
                _hub.Logger.LogDebug("Dropped the value {Value} of the {Report} report of node {NodeId}, endpoint {Endpoint}, as the entry {Entry} holds another value.", value.Name, report.Label, NodeId, key.Endpoint, key.EntryName);
                break;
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
            GetOrCreateFor(effect, new(ZWaveComponentKind.PresenceSensor, endpoint), source) is ZWavePresenceSensor presenceSensor)
        {
            presenceSensor.Apply(isPresent, timestamp);
        }

        if (effect.IsTampered is { } isTampered &&
            GetOrCreateFor(effect, new(ZWaveComponentKind.Tamper, 0), source) is ZWaveTamperSensor tamperSensor)
        {
            tamperSensor.Apply(isTampered, timestamp);
        }
    }
}
