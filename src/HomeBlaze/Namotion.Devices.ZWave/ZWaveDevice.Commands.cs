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
        var hasRainRate = _rainRateEndpoints.Contains(endpoint) || RainSensors.ContainsKey(endpoint);
        var target = ZWaveSensorMapping.ClassifyMultilevel(report.SensorType, report.Scale, hasRainRate);
        var value = ZWaveSensorMapping.ConvertMultilevel(target, report.Scale, rawValue);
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
            case ZWaveRainSensor rainSensor when target == ZWaveSensorTarget.RainRate:
                rainSensor.ApplyRainRate(value, timestamp);
                break;
            case ZWaveRainSensor rainSensor:
                rainSensor.ApplyTotalRain(value, timestamp);
                break;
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
            sensor.Apply(ZWaveSensorMapping.GetMeterLabel(report.MeterType, report.Scale), value, report.ScaleDefinition?.Unit, timestamp);
        }
    }
}
