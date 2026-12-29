using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Network;

/// <summary>Reads the current notification states of an endpoint, for the dynamic part of the interview.</summary>
internal static class NotificationRefresh
{
    /// <summary>
    /// From Notification version 2, sends Notification Get for each supported notification type this library defines
    /// with state variables, at most <see cref="TypeQueries.Maximum"/>; a missing report is ignored.
    /// </summary>
    /// <exception cref="ZWaveTransmitException">The node did not acknowledge a Get.</exception>
    /// <exception cref="ZWaveTimeoutException">The controller did not answer in time.</exception>
    /// <exception cref="ZWaveControllerException">The controller rejected a request.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public static async Task RunAsync(ZWaveEndpoint endpoint, EndpointState state, CancellationToken cancellationToken)
    {
        if (CommandEncoding.GetInterviewVersion(state, ZWaveCommandClassId.Notification) < NotificationSupportedGet.MinimumVersion
            || state.GetCapabilityReport<NotificationSupportedReport>() is not { } supported)
        {
            return;
        }

        // As in zwave-js, each type is asked without an event (Event 0 from version 3), which the node answers with the
        // type's current state, or with the event 0xFE when none is pending. Unlike zwave-js, a type with stateless events
        // only, such as Emergency Alarm, is not asked, as its answer would repeat an old event as if it just happened.
        var notificationTypes = TypeQueries.SelectDefined(supported.GetSupportedNotificationTypes())
            .Where(notificationType => ZWaveNotificationTypes.Get((byte)notificationType) is { Variables.IsEmpty: false });
        foreach (var notificationType in notificationTypes)
        {
            await endpoint.GetOrNullAsync<NotificationReport>(
                new NotificationGet { V1AlarmType = 0, NotificationType = notificationType, Event = 0 },
                report => report.NotificationType == notificationType,
                cancellationToken).ConfigureAwait(false);
        }
    }
}
