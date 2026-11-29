using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave.Mapping;

/// <summary>
/// Decides from the facts of a complete node which components it gets. A root endpoint maps only the command classes that
/// no Multi Channel endpoint has; a command class without its supported report is report-defined at its endpoint.
/// </summary>
internal static class ZWaveComponentPlanner
{
    /// <summary>Plans the components of a node.</summary>
    public static ZWaveComponentPlan Plan(ZWaveNodeFacts node)
    {
        var components = new Dictionary<ZWaveComponentKey, ZWaveCommandClassId>();
        var reportDefined = new HashSet<(byte Endpoint, ZWaveCommandClassId CommandClass)>();
        var commandClassesOfEndpoints = new HashSet<ZWaveCommandClassId>();
        foreach (var endpoint in node.Endpoints)
        {
            if (endpoint.Index > 0)
            {
                commandClassesOfEndpoints.UnionWith(endpoint.CommandClasses.Keys);
            }
        }

        foreach (var endpoint in node.Endpoints)
        {
            var view = new EndpointView(endpoint, endpoint.Index == 0 ? commandClassesOfEndpoints : null, components, reportDefined);
            PlanActuators(view);
            PlanMultilevelSensors(view);
            PlanMeters(view);
            PlanNotifications(view);
            PlanSensorAlarms(view);
            PlanBinarySensors(view);
            PlanNodeComponents(view);
        }

        return new ZWaveComponentPlan(components, reportDefined);
    }

    private static void PlanActuators(EndpointView view)
    {
        var endpoint = view.Endpoint;
        if (view.Maps(ZWaveCommandClassId.SwitchBinary))
        {
            view.Add(new(ZWaveComponentKind.Switch, endpoint.Index), ZWaveCommandClassId.SwitchBinary);
        }

        if (view.Maps(ZWaveCommandClassId.SwitchMultilevel))
        {
            var kind = ZWaveDeviceClasses.IsMotorControl(endpoint.GenericDeviceClass, endpoint.SpecificDeviceClass)
                ? ZWaveComponentKind.RollerShutter
                : ZWaveComponentKind.Dimmer;
            view.Add(new(kind, endpoint.Index), ZWaveCommandClassId.SwitchMultilevel);
        }

        // Many sensors list Basic only for compatibility, so it is shown only for the actuator device classes and only
        // when no switch command class on this endpoint, or for the root on any endpoint, controls the device instead.
        if (view.Maps(ZWaveCommandClassId.Basic) && !view.HasSwitchCommandClass)
        {
            if (endpoint.GenericDeviceClass == ZWaveDeviceClasses.GenericBinarySwitch)
            {
                view.Add(new(ZWaveComponentKind.Switch, endpoint.Index), ZWaveCommandClassId.Basic);
            }
            else if (endpoint.GenericDeviceClass == ZWaveDeviceClasses.GenericMultilevelSwitch)
            {
                view.Add(new(ZWaveComponentKind.Dimmer, endpoint.Index), ZWaveCommandClassId.Basic);
            }
        }
    }

    private static void PlanMultilevelSensors(EndpointView view)
    {
        const ZWaveCommandClassId commandClass = ZWaveCommandClassId.SensorMultilevel;
        if (!view.Maps(commandClass))
        {
            return;
        }

        var endpoint = view.Endpoint;
        var supported = endpoint.GetCapabilityReport<SensorMultilevelSupportedSensorReport>();
        if (supported is null)
        {
            view.AddReportDefined(commandClass);
            return;
        }

        var sensorTypes = supported.GetSupportedSensorTypes();
        var hasRainRate = sensorTypes.Contains(SensorMultilevelSensorType.RainRate);
        foreach (var sensorType in sensorTypes)
        {
            var scales = endpoint.GetCapabilityReport<SensorMultilevelSupportedScaleReport>(report => report.SensorType == sensorType)?.GetSupportedScales();
            if (scales is null || scales.Value.IsEmpty)
            {
                PlanMultilevelSensorWithoutScales(view, sensorType, hasRainRate);
                continue;
            }

            foreach (var scale in scales.Value)
            {
                var target = ZWaveSensorMapping.ClassifyMultilevel(sensorType, scale, hasRainRate);
                view.Add(target == ZWaveSensorTarget.Generic
                    ? new(ZWaveComponentKind.Sensor, endpoint.Index, Name: ZWaveSensorMapping.GetMultilevelName(sensorType))
                    : new(ZWaveSensorMapping.GetKind(target), endpoint.Index), commandClass);
            }
        }
    }

    // Without the scales, the node reports in a scale of its choice, such as lux rather than percent for luminance: the
    // first report creates the component, and only a contract that scale 0 maps is shown before it.
    private static void PlanMultilevelSensorWithoutScales(EndpointView view, SensorMultilevelSensorType sensorType, bool hasRainRate)
    {
        view.AddReportDefined(ZWaveCommandClassId.SensorMultilevel);
        var target = ZWaveSensorMapping.ClassifyMultilevel(sensorType, 0, hasRainRate);
        if (target != ZWaveSensorTarget.Generic)
        {
            view.Add(new(ZWaveSensorMapping.GetKind(target), view.Endpoint.Index), ZWaveCommandClassId.SensorMultilevel);
        }
    }

    private static void PlanMeters(EndpointView view)
    {
        const ZWaveCommandClassId commandClass = ZWaveCommandClassId.Meter;
        if (!view.Maps(commandClass))
        {
            return;
        }

        var supported = view.Endpoint.GetCapabilityReport<MeterSupportedReport>();
        if (supported is null)
        {
            view.AddReportDefined(commandClass);
            return;
        }

        foreach (var scale in supported.GetSupportedScales())
        {
            view.Add(ZWaveSensorMapping.ClassifyMeter(supported.MeterType, scale) == ZWaveMeterTarget.Generic
                ? new(ZWaveComponentKind.Sensor, view.Endpoint.Index, Name: ZWaveSensorMapping.GetMeterName(supported.MeterType, scale))
                : new(ZWaveComponentKind.Meter, view.Endpoint.Index), commandClass);
        }
    }

    private static void PlanNotifications(EndpointView view)
    {
        const ZWaveCommandClassId commandClass = ZWaveCommandClassId.Notification;
        if (!view.Maps(commandClass))
        {
            return;
        }

        var endpoint = view.Endpoint;
        var supported = endpoint.GetCapabilityReport<NotificationSupportedReport>();
        if (supported is null || supported.V1Alarm)
        {
            view.AddReportDefined(commandClass);
        }

        if (supported is null)
        {
            return;
        }

        foreach (var notificationType in supported.GetSupportedNotificationTypes())
        {
            view.Add(new(ZWaveComponentKind.Notification, endpoint.Index, Name: ZWaveNotificationMapping.GetTypeName(notificationType)), commandClass);
            var events = endpoint.GetCapabilityReport<NotificationEventSupportedReport>(report => report.NotificationType == notificationType);
            if (events is null)
            {
                view.AddReportDefined(commandClass);
                continue;
            }

            foreach (var kind in ZWaveNotificationMapping.GetKinds(notificationType, events.GetSupportedEvents()))
            {
                view.Add(StateKey(kind, endpoint.Index), commandClass);
            }
        }
    }

    private static void PlanSensorAlarms(EndpointView view)
    {
        const ZWaveCommandClassId commandClass = ZWaveCommandClassId.SensorAlarm;
        if (!view.Maps(commandClass))
        {
            return;
        }

        var supported = view.Endpoint.GetCapabilityReport<SensorAlarmSupportedReport>();
        if (supported is null)
        {
            view.AddReportDefined(commandClass);
            return;
        }

        foreach (var sensorType in supported.GetSupportedSensorTypes())
        {
            view.Add(ZWaveNotificationMapping.GetSensorAlarmKind(sensorType) is { } kind
                ? new(kind, view.Endpoint.Index)
                : new(ZWaveComponentKind.Notification, view.Endpoint.Index, Name: ZWaveNotificationMapping.GetSensorAlarmName(sensorType)), commandClass);
        }
    }

    private static void PlanBinarySensors(EndpointView view)
    {
        const ZWaveCommandClassId commandClass = ZWaveCommandClassId.SensorBinary;
        if (!view.Maps(commandClass))
        {
            return;
        }

        var supported = view.Endpoint.GetCapabilityReport<SensorBinarySupportedSensorReport>();
        if (supported is null)
        {
            view.AddReportDefined(commandClass);
            return;
        }

        foreach (var sensorType in supported.GetSupportedSensorTypes())
        {
            view.Add(ZWaveNotificationMapping.GetBinarySensorKind(sensorType) is { } kind
                ? StateKey(kind, view.Endpoint.Index)
                : new(ZWaveComponentKind.Sensor, view.Endpoint.Index, Name: ZWaveNotificationMapping.GetBinarySensorName(sensorType)), commandClass);
        }
    }

    // The tamper sensor belongs to the node, whichever endpoint reports it.
    private static ZWaveComponentKey StateKey(ZWaveComponentKind kind, byte endpoint) =>
        new(kind, kind == ZWaveComponentKind.Tamper ? (byte)0 : endpoint);

    // Battery and Central Scene belong to the node, whichever endpoint lists them.
    private static void PlanNodeComponents(EndpointView view)
    {
        var endpoint = view.Endpoint;
        if (endpoint.Supports(ZWaveCommandClassId.Battery))
        {
            view.Add(new(ZWaveComponentKind.Battery, 0), ZWaveCommandClassId.Battery);
        }

        if (!endpoint.Supports(ZWaveCommandClassId.CentralScene))
        {
            return;
        }

        if (endpoint.GetCapabilityReport<CentralSceneSupportedReport>()?.SupportedScenes is not { } scenes)
        {
            view.AddReportDefined(ZWaveCommandClassId.CentralScene);
            return;
        }

        for (var scene = 1; scene <= scenes; scene++)
        {
            view.Add(new(ZWaveComponentKind.Button, 0, Scene: scene), ZWaveCommandClassId.CentralScene);
        }
    }

    private readonly struct EndpointView(
        ZWaveEndpointFacts endpoint,
        HashSet<ZWaveCommandClassId>? commandClassesOfEndpoints,
        Dictionary<ZWaveComponentKey, ZWaveCommandClassId> components,
        HashSet<(byte Endpoint, ZWaveCommandClassId CommandClass)> reportDefined)
    {
        public ZWaveEndpointFacts Endpoint => endpoint;

        public bool HasSwitchCommandClass =>
            endpoint.Supports(ZWaveCommandClassId.SwitchBinary) ||
            endpoint.Supports(ZWaveCommandClassId.SwitchMultilevel) ||
            commandClassesOfEndpoints?.Contains(ZWaveCommandClassId.SwitchBinary) == true ||
            commandClassesOfEndpoints?.Contains(ZWaveCommandClassId.SwitchMultilevel) == true;

        public bool Maps(ZWaveCommandClassId commandClass) =>
            endpoint.Supports(commandClass) && commandClassesOfEndpoints?.Contains(commandClass) != true;

        // The first command class that plans a key keeps it, such as Notification before Sensor Alarm.
        public void Add(ZWaveComponentKey key, ZWaveCommandClassId commandClass) => components.TryAdd(key, commandClass);

        public void AddReportDefined(ZWaveCommandClassId commandClass) => reportDefined.Add((endpoint.Index, commandClass));
    }
}
