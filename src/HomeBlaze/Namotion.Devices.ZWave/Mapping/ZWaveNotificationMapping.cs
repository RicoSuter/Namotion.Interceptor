using System.Collections.Immutable;
using HomeBlaze.Abstractions.Sensors;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave.Mapping;

/// <summary>
/// Maps Notification, Sensor Alarm and Binary Sensor reports to the alarm, door, presence and tamper states, following the
/// state variables of the notification registry.
/// </summary>
internal static class ZWaveNotificationMapping
{
    // Events and states of Definitions/Registries/notification-types.json in the SDK.
    private const byte IdleEvent = 0x00;
    private const byte DetectedWithLocation = 0x01;
    private const byte Detected = 0x02;
    private const byte CoverRemoved = 0x03;
    private const byte InvalidCode = 0x04;
    private const byte MotionWithLocation = 0x07;
    private const byte Motion = 0x08;
    private const byte ProductMoved = 0x09;
    private const byte DoorOpen = 0x16;
    private const byte DoorClosed = 0x17;

    // Sensor types of Sensor Alarm and Binary Sensor.
    private const byte AlarmSmoke = 1;
    private const byte AlarmCarbonMonoxide = 2;
    private const byte AlarmWater = 5;
    private const byte BinarySmoke = 2;
    private const byte BinaryCarbonMonoxide = 3;
    private const byte BinaryWater = 6;
    private const byte BinaryTamper = 8;
    private const byte BinaryDoorWindow = 10;
    private const byte BinaryMotion = 12;

    // Names of the Sensor Alarm and Binary Sensor types, indexed by type; Binary Sensor type 0 is reserved.
    private static readonly string[] SensorAlarmTypeNames = ["GeneralPurpose", "Smoke", "CarbonMonoxide", "CarbonDioxide", "Heat", "Water"];
    private static readonly string?[] BinarySensorTypeNames =
    [
        null, "GeneralPurpose", "Smoke", "CarbonMonoxide", "CarbonDioxide", "Heat", "Water", "Freeze", "Tamper", "Auxiliary",
        "DoorWindow", "Tilt", "Motion", "GlassBreak"
    ];

    // Built once, as a sensor alarm or binary sensor names the generic entry of its reading on every report.
    private static readonly string[] SensorAlarmNames = [.. SensorAlarmTypeNames.Select(name => "SensorAlarm" + name)];
    private static readonly string?[] BinarySensorNames = [.. BinarySensorTypeNames.Select(name => name is null ? null : "Binary" + name)];

    /// <summary>
    /// Interprets a notification: an event sets its state; an idle report clears the state its first event parameter
    /// names, or every state of the type when it names none (also event 0xFE and status "no pending notifications").
    /// Test, silence and maintenance events and version 1 alarms set nothing.
    /// </summary>
    public static ZWaveNotificationEffect Interpret(NotificationReport report)
    {
        if (report.NotificationType is not { } notificationType)
        {
            return default;
        }

        return report.IsIdle
            ? InterpretIdle(notificationType, GetIdleState(report))
            : InterpretEvent(notificationType, report.Event);
    }

    /// <summary>Gets the component kinds a notification type gets for its supported events.</summary>
    public static IEnumerable<ZWaveComponentKind> GetKinds(NotificationType notificationType, ImmutableArray<byte> supportedEvents)
    {
        switch (notificationType)
        {
            case NotificationType.Smoke when HasAny(supportedEvents, DetectedWithLocation, Detected):
                yield return ZWaveComponentKind.SmokeSensor;
                break;
            case NotificationType.Co when HasAny(supportedEvents, DetectedWithLocation, Detected):
                yield return ZWaveComponentKind.CarbonMonoxideSensor;
                break;
            case NotificationType.Water when HasAny(supportedEvents, DetectedWithLocation, Detected):
                yield return ZWaveComponentKind.WaterLeakSensor;
                break;
            case NotificationType.AccessControl when HasAny(supportedEvents, DoorOpen, DoorClosed):
                yield return ZWaveComponentKind.DoorSensor;
                break;
            case NotificationType.HomeSecurity:
                if (HasAny(supportedEvents, MotionWithLocation, Motion))
                {
                    yield return ZWaveComponentKind.PresenceSensor;
                }

                if (HasAny(supportedEvents, CoverRemoved, InvalidCode, ProductMoved))
                {
                    yield return ZWaveComponentKind.Tamper;
                }

                break;
        }
    }

    /// <summary>Gets the name of the generic entry of a notification: the notification type, or <c>Alarm{type}</c> for a version 1 alarm.</summary>
    public static string GetNotificationName(NotificationReport report) =>
        report.NotificationType is { } notificationType ? GetTypeName(notificationType) : $"Alarm{report.V1AlarmType}";

    /// <summary>Gets the name of a notification type: the generated member, or <c>Type{n}</c>.</summary>
    public static string GetTypeName(NotificationType notificationType) =>
        notificationType != NotificationType.First && Enum.IsDefined(notificationType) ? notificationType.ToString() : $"Type{(byte)notificationType}";

    /// <summary>Interprets a sensor alarm: type 1 smoke, 2 carbon monoxide and 5 water map; other types set nothing.</summary>
    public static ZWaveNotificationEffect InterpretSensorAlarm(SensorAlarmReport report) => report.SensorType switch
    {
        AlarmSmoke => new(IsSmokeDetected: report.IsAlarm),
        AlarmCarbonMonoxide => new(IsCarbonMonoxideDetected: report.IsAlarm),
        AlarmWater => new(IsLeakDetected: report.IsAlarm),
        _ => default
    };

    /// <summary>Gets the component kind of a sensor alarm type, or null for a generic notification entry.</summary>
    public static ZWaveComponentKind? GetSensorAlarmKind(byte sensorType) => sensorType switch
    {
        AlarmSmoke => ZWaveComponentKind.SmokeSensor,
        AlarmCarbonMonoxide => ZWaveComponentKind.CarbonMonoxideSensor,
        AlarmWater => ZWaveComponentKind.WaterLeakSensor,
        _ => null
    };

    /// <summary>Gets the name of the generic entry of a sensor alarm type, such as <c>SensorAlarmHeat</c>.</summary>
    public static string GetSensorAlarmName(byte sensorType) =>
        sensorType < SensorAlarmNames.Length ? SensorAlarmNames[sensorType] : "SensorAlarm" + GetSensorAlarmTypeName(sensorType);

    /// <summary>Gets the name of a sensor alarm type, such as <c>Heat</c>, or <c>Type{n}</c>.</summary>
    public static string GetSensorAlarmTypeName(byte sensorType) =>
        sensorType < SensorAlarmTypeNames.Length ? SensorAlarmTypeNames[sensorType] : $"Type{sensorType}";

    /// <summary>
    /// Interprets a binary sensor: smoke, carbon monoxide, water, tamper, door or window (detected is open) and motion
    /// map; other types and an unknown value set nothing.
    /// </summary>
    public static ZWaveNotificationEffect InterpretBinarySensor(byte? sensorType, bool? isDetected)
    {
        if (isDetected is not { } detected)
        {
            return default;
        }

        return sensorType switch
        {
            BinarySmoke => new(IsSmokeDetected: detected),
            BinaryCarbonMonoxide => new(IsCarbonMonoxideDetected: detected),
            BinaryWater => new(IsLeakDetected: detected),
            BinaryTamper => new(IsTampered: detected),
            BinaryDoorWindow => new(DoorState: detected ? DoorState.Open : DoorState.Closed),
            BinaryMotion => new(IsPresent: detected),
            _ => default
        };
    }

    /// <summary>Gets the component kind of a binary sensor type, or null for a generic sensor entry.</summary>
    public static ZWaveComponentKind? GetBinarySensorKind(byte sensorType) => sensorType switch
    {
        BinarySmoke => ZWaveComponentKind.SmokeSensor,
        BinaryCarbonMonoxide => ZWaveComponentKind.CarbonMonoxideSensor,
        BinaryWater => ZWaveComponentKind.WaterLeakSensor,
        BinaryTamper => ZWaveComponentKind.Tamper,
        BinaryDoorWindow => ZWaveComponentKind.DoorSensor,
        BinaryMotion => ZWaveComponentKind.PresenceSensor,
        _ => null
    };

    /// <summary>Gets the name of the generic entry of a binary sensor type, such as <c>BinaryFreeze</c>; <c>BinarySensor</c> without a type.</summary>
    public static string GetBinarySensorName(byte? sensorType) =>
        sensorType is { } type && type < BinarySensorNames.Length && BinarySensorNames[type] is { } name ? name : "Binary" + GetBinarySensorTypeName(sensorType);

    /// <summary>Gets the name of a binary sensor type, such as <c>Freeze</c>, <c>Type{n}</c>, or <c>Sensor</c> without a type.</summary>
    public static string GetBinarySensorTypeName(byte? sensorType)
    {
        if (sensorType is not { } type)
        {
            return "Sensor";
        }

        return type < BinarySensorTypeNames.Length && BinarySensorTypeNames[type] is { } name ? name : $"Type{type}";
    }

    // The state an idle report ends, from its first event parameter; null when it ends every state of the type.
    private static byte? GetIdleState(NotificationReport report) =>
        report.Event == IdleEvent &&
        report.NotificationStatus != NotificationStatus.NoPendingNotifications &&
        report.EventParameter is { Length: >= 1 } parameter
            ? parameter.Span[0]
            : null;

    private static ZWaveNotificationEffect InterpretIdle(NotificationType notificationType, byte? state) => notificationType switch
    {
        NotificationType.Smoke => new(IsSmokeDetected: ClearedBy(state, DetectedWithLocation, Detected)),
        NotificationType.Co => new(IsCarbonMonoxideDetected: ClearedBy(state, DetectedWithLocation, Detected)),
        NotificationType.Water => new(IsLeakDetected: ClearedBy(state, DetectedWithLocation, Detected)),
        NotificationType.HomeSecurity => new(
            IsPresent: ClearedBy(state, MotionWithLocation, Motion),
            IsTampered: ClearedBy(state, CoverRemoved)) { IsAmbiguous = state is null },
        _ => default
    };

    private static ZWaveNotificationEffect InterpretEvent(NotificationType notificationType, byte? notificationEvent) => notificationType switch
    {
        NotificationType.Smoke => new(IsSmokeDetected: DetectedBy(notificationEvent, DetectedWithLocation, Detected)),
        NotificationType.Co => new(IsCarbonMonoxideDetected: DetectedBy(notificationEvent, DetectedWithLocation, Detected)),
        NotificationType.Water => new(IsLeakDetected: DetectedBy(notificationEvent, DetectedWithLocation, Detected)),
        NotificationType.AccessControl => new(DoorState: notificationEvent switch
        {
            DoorOpen => DoorState.Open,
            DoorClosed => DoorState.Closed,
            _ => null
        }),
        NotificationType.HomeSecurity => new(
            IsPresent: DetectedBy(notificationEvent, MotionWithLocation, Motion),
            IsTampered: DetectedBy(notificationEvent, CoverRemoved, InvalidCode, ProductMoved)),
        _ => default
    };

    // A null state is an idle report for the whole type.
    private static bool? ClearedBy(byte? state, params ReadOnlySpan<byte> states) =>
        state is not { } value || states.Contains(value) ? false : null;

    private static bool? DetectedBy(byte? notificationEvent, params ReadOnlySpan<byte> events) =>
        notificationEvent is { } value && events.Contains(value) ? true : null;

    private static bool HasAny(ImmutableArray<byte> values, params ReadOnlySpan<byte> candidates)
    {
        foreach (var candidate in candidates)
        {
            if (values.Contains(candidate))
            {
                return true;
            }
        }

        return false;
    }
}
