using Namotion.ZWave.Network;

namespace Namotion.ZWave.CommandClasses;

/// <summary>Notification (Alarm in version 1 and 2) of an endpoint.</summary>
public sealed class NotificationApi : ZWaveCommandClassApi
{
    internal NotificationApi(ZWaveEndpoint endpoint)
        : base(endpoint, ZWaveCommandClassId.Notification)
    {
    }

    /// <summary>Gets the supported notification types the interview read (version 2), or null.</summary>
    public NotificationSupportedReport? Supported => Endpoint.GetCapabilityReport<NotificationSupportedReport>();

    /// <summary>Gets the supported events of a notification type the interview read (version 3), or null.</summary>
    public NotificationEventSupportedReport? FindSupportedEvents(NotificationType notificationType) =>
        Endpoint.GetCapabilityReport<NotificationEventSupportedReport>(report => report.NotificationType == notificationType);

    /// <summary>
    /// Reads the state of a notification type (version 2); only a report of that type answers. The
    /// <paramref name="notificationEvent"/> is sent from version 3.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The endpoint reported a Notification version below 2; thrown before anything is queued.</exception>
    /// <inheritdoc cref="ZWaveEndpoint.GetAsync{TReport}" path="/exception"/>
    public Task<NotificationReport> GetAsync(NotificationType notificationType, byte? notificationEvent = null, CancellationToken cancellationToken = default)
    {
        // Version 1 would drop the type silently and ask for alarm type 0 instead.
        if (CommandEncoding.GetEncodingVersion(Endpoint, CommandClass) < 2)
        {
            throw new ArgumentOutOfRangeException(nameof(notificationType), notificationType, "Notification Get with a notification type exists from command class version 2.");
        }

        return Endpoint.GetAsync<NotificationReport>(
            new NotificationGet { V1AlarmType = 0, NotificationType = notificationType, Event = notificationEvent },
            report => report.NotificationType == notificationType,
            cancellationToken);
    }

    /// <summary>Reads a version 1 alarm type (Alarm Get); only a report of that alarm type answers.</summary>
    /// <inheritdoc cref="ZWaveEndpoint.GetAsync{TReport}" path="/exception"/>
    public Task<NotificationReport> GetAlarmAsync(byte alarmType, CancellationToken cancellationToken = default) =>
        Endpoint.GetAsync<NotificationReport>(
            new NotificationGet { V1AlarmType = alarmType },
            report => report.V1AlarmType == alarmType,
            cancellationToken);

    /// <summary>Reads the supported notification types (version 2).</summary>
    /// <inheritdoc cref="ZWaveEndpoint.GetAsync{TReport}" path="/exception"/>
    public Task<NotificationSupportedReport> GetSupportedAsync(CancellationToken cancellationToken = default) =>
        Endpoint.GetAsync<NotificationSupportedReport>(new NotificationSupportedGet(), cancellationToken: cancellationToken);

    /// <summary>Reads the supported events of a notification type (version 3).</summary>
    /// <inheritdoc cref="ZWaveEndpoint.GetAsync{TReport}" path="/exception"/>
    public Task<NotificationEventSupportedReport> GetSupportedEventsAsync(NotificationType notificationType, CancellationToken cancellationToken = default) =>
        Endpoint.GetAsync<NotificationEventSupportedReport>(
            new NotificationEventSupportedGet { NotificationType = notificationType },
            report => report.NotificationType == notificationType,
            cancellationToken);
}
