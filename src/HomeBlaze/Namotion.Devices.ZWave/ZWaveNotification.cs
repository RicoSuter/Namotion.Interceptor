using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Devices.ZWave.Mapping;
using Namotion.Interceptor.Attributes;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave;

/// <summary>
/// The last notification of one type of an endpoint, also of a version 1 alarm or a sensor alarm without a contract:
/// its type, event and status as the device reports them.
/// </summary>
[InterceptorSubject]
public partial class ZWaveNotification : ZWaveComponent, ITitleProvider, IIconProvider
{
    private const string IdleLabel = "Idle";

    internal ZWaveNotification(ZWaveDevice device, ZWaveComponentKey key, ZWaveCommandClassId source)
        : base(device, key, source)
    {
        NotificationType = null;
        Event = null;
        EventLabel = null;
        Status = null;
    }

    /// <summary>Gets the notification type, such as "Access Control", "Alarm 12" for a version 1 alarm or "Sensor alarm Heat".</summary>
    [State(Position = 1)]
    public partial string? NotificationType { get; internal set; }

    /// <summary>Gets the event, or null for a version 1 alarm or a sensor alarm.</summary>
    [State(Position = 2, IsDiscrete = true)]
    public partial int? Event { get; internal set; }

    /// <summary>Gets the state or event the device reported, "Idle" when it ended, or null for an unknown event.</summary>
    [State(Position = 3, IsDiscrete = true)]
    public partial string? EventLabel { get; internal set; }

    /// <summary>Gets the notification status (0 off, 255 on), the level of a version 1 alarm, or the state of a sensor alarm.</summary>
    [State(Position = 4, IsDiscrete = true)]
    public partial int? Status { get; internal set; }

    /// <inheritdoc />
    [Derived]
    public string? Title => NotificationType ?? Key.Name;

    /// <inheritdoc />
    [Derived]
    public string IconName => "NotificationsActive";

    internal void Apply(NotificationReport report, DateTimeOffset timestamp)
    {
        if (report.NotificationType is { } notificationType)
        {
            NotificationType = report.TypeDefinition?.Name ?? $"Notification {(byte)notificationType}";
            Event = report.Event;
            EventLabel = report.IsIdle ? IdleLabel : report.State?.Label ?? report.EventDefinition?.Label;
            Status = report.NotificationStatus is { } status ? (int)status : null;
        }
        else
        {
            // The label depends only on the entry's key, and building it allocates, so it is built for the first report.
            NotificationType ??= $"Alarm {report.V1AlarmType}";
            Event = null;
            EventLabel = null;
            Status = report.V1AlarmLevel;
        }

        LastUpdated = timestamp;
    }

    internal void Apply(SensorAlarmReport report, DateTimeOffset timestamp)
    {
        // As for a version 1 alarm, the label is built for the first report only.
        NotificationType ??= $"Sensor alarm {ZWaveNotificationMapping.GetSensorAlarmTypeName(report.SensorType)}";
        Event = null;
        EventLabel = report.IsAlarm ? "Alarm" : IdleLabel;
        Status = report.SensorState;
        LastUpdated = timestamp;
    }
}
