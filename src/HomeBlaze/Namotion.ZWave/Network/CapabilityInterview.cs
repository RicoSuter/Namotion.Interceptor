using System.Collections.Immutable;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Network;

/// <summary>
/// The static parts of a node's command classes: per endpoint, each supported command class not interviewed yet reads
/// its supported reports, which become the endpoint's capability reports. A command class without a static part, or in a
/// version without one, is marked interviewed at once, and a missing report is left out, so a later attempt resumes at
/// the first command class not interviewed. Every result is applied on the dispatch loop.
/// </summary>
internal sealed class CapabilityInterview(ZWaveNetwork network, ZWaveNode node)
{
    /// <summary>Interviews the static parts that are not complete; Wake Up first, then in ascending order.</summary>
    /// <exception cref="ZWaveTimeoutException">The controller did not answer in time.</exception>
    /// <exception cref="ZWaveTransmitException">The node did not acknowledge a command.</exception>
    /// <exception cref="ZWaveControllerException">The controller rejected a request.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        foreach (var endpoint in node.Endpoints)
        {
            var pending = endpoint.State.CommandClasses
                .Where(entry => entry.Value is { IsSupported: true, IsInterviewed: false })
                .Select(entry => entry.Key)
                .OrderBy(id => id != ZWaveCommandClassId.WakeUp)
                .ThenBy(id => id)
                .ToArray();
            foreach (var commandClass in pending)
            {
                var reports = await InterviewAsync(endpoint, commandClass, cancellationToken).ConfigureAwait(false);
                await network.InvokeAsync(() =>
                {
                    endpoint.State = endpoint.State.WithCapabilityReports(commandClass, reports);
                    network.RequestNodeCacheSave();
                }).ConfigureAwait(false);
            }
        }
    }

    private Task<ImmutableArray<IZWaveCommand>> InterviewAsync(ZWaveEndpoint endpoint, ZWaveCommandClassId commandClass, CancellationToken cancellationToken) => commandClass switch
    {
        ZWaveCommandClassId.WakeUp when endpoint.Index == 0 => WakeUpInterview.RunAsync(network, endpoint, cancellationToken),
        ZWaveCommandClassId.SwitchMultilevel => GetSupportedAsync<SwitchMultilevelSupportedReport>(endpoint, new SwitchMultilevelSupportedGet(), cancellationToken),
        ZWaveCommandClassId.SensorBinary => GetSupportedAsync<SensorBinarySupportedSensorReport>(endpoint, new SensorBinarySupportedGetSensor(), cancellationToken),
        ZWaveCommandClassId.SensorMultilevel => InterviewSensorMultilevelAsync(endpoint, cancellationToken),
        ZWaveCommandClassId.Meter => GetSupportedAsync<MeterSupportedReport>(endpoint, new MeterSupportedGet(), cancellationToken),
        ZWaveCommandClassId.Notification => InterviewNotificationAsync(endpoint, cancellationToken),
        ZWaveCommandClassId.SensorAlarm => GetSupportedAsync<SensorAlarmSupportedReport>(endpoint, new SensorAlarmSupportedGet(), cancellationToken),
        ZWaveCommandClassId.CentralScene => GetSupportedAsync<CentralSceneSupportedReport>(endpoint, new CentralSceneSupportedGet(), cancellationToken),
        _ => Task.FromResult(ImmutableArray<IZWaveCommand>.Empty)
    };

    // Then the supported scales of each supported sensor type.
    private static async Task<ImmutableArray<IZWaveCommand>> InterviewSensorMultilevelAsync(ZWaveEndpoint endpoint, CancellationToken cancellationToken)
    {
        var reports = await GetSupportedAsync<SensorMultilevelSupportedSensorReport>(endpoint, new SensorMultilevelSupportedGetSensor(), cancellationToken).ConfigureAwait(false);
        if (reports.IsEmpty)
        {
            return reports;
        }

        var builder = reports.ToBuilder();
        foreach (var sensorType in ((SensorMultilevelSupportedSensorReport)reports[0]).GetSupportedSensorTypes())
        {
            var scales = await InterviewRequests.GetOrNullAsync<SensorMultilevelSupportedScaleReport>(
                endpoint,
                new SensorMultilevelSupportedGetScale { SensorType = sensorType },
                report => report.SensorType == sensorType,
                cancellationToken).ConfigureAwait(false);
            if (scales is not null)
            {
                builder.Add(scales);
            }
        }

        return builder.ToImmutable();
    }

    // Then, from version 3, the supported events of each supported notification type.
    private static async Task<ImmutableArray<IZWaveCommand>> InterviewNotificationAsync(ZWaveEndpoint endpoint, CancellationToken cancellationToken)
    {
        var reports = await GetSupportedAsync<NotificationSupportedReport>(endpoint, new NotificationSupportedGet(), cancellationToken).ConfigureAwait(false);
        if (reports.IsEmpty || CommandEncoding.GetVersion(endpoint, ZWaveCommandClassId.Notification) < NotificationEventSupportedGet.MinimumVersion)
        {
            return reports;
        }

        var builder = reports.ToBuilder();
        foreach (var notificationType in ((NotificationSupportedReport)reports[0]).GetSupportedNotificationTypes())
        {
            var events = await InterviewRequests.GetOrNullAsync<NotificationEventSupportedReport>(
                endpoint,
                new NotificationEventSupportedGet { NotificationType = notificationType },
                report => report.NotificationType == notificationType,
                cancellationToken).ConfigureAwait(false);
            if (events is not null)
            {
                builder.Add(events);
            }
        }

        return builder.ToImmutable();
    }

    // Empty when the endpoint's version has no such Get or the report is missing.
    private static async Task<ImmutableArray<IZWaveCommand>> GetSupportedAsync<TReport>(ZWaveEndpoint endpoint, IZWaveCommand request, CancellationToken cancellationToken)
        where TReport : class, IZWaveCommand<TReport>
    {
        if (CommandEncoding.GetVersion(endpoint, TReport.CommandClassId) < TReport.MinimumVersion)
        {
            return [];
        }

        var report = await InterviewRequests.GetOrNullAsync<TReport>(endpoint, request, null, cancellationToken).ConfigureAwait(false);
        return report is null ? [] : [report];
    }
}
