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
                await network.UpdateEndpointAsync(endpoint, state => state.WithCapabilityReports(commandClass, reports)).ConfigureAwait(false);
            }
        }
    }

    // Wake Up and the lifeline belong to the root only.
    private Task<ImmutableArray<IZWaveCommand>> InterviewAsync(ZWaveEndpoint endpoint, ZWaveCommandClassId commandClass, CancellationToken cancellationToken)
    {
        if (endpoint.Index == 0 && commandClass == ZWaveCommandClassId.WakeUp)
        {
            return WakeUpInterview.RunAsync(network, endpoint, cancellationToken);
        }

        if (endpoint.Index == 0 && commandClass is ZWaveCommandClassId.Association or ZWaveCommandClassId.MultiChannelAssociation)
        {
            return LifelineInterview.RunAsync(network, endpoint, commandClass, cancellationToken);
        }

        return InterviewSupportedAsync(endpoint, commandClass, cancellationToken);
    }

    private static Task<ImmutableArray<IZWaveCommand>> InterviewSupportedAsync(ZWaveEndpoint endpoint, ZWaveCommandClassId commandClass, CancellationToken cancellationToken) => commandClass switch
    {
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
        return reports.IsEmpty
            ? reports
            : await AddPerTypeReportsAsync(
                endpoint,
                reports,
                ((SensorMultilevelSupportedSensorReport)reports[0]).GetSupportedSensorTypes(),
                static sensorType => new SensorMultilevelSupportedGetScale { SensorType = sensorType },
                static (SensorMultilevelSupportedScaleReport report, SensorMultilevelSensorType sensorType) => report.SensorType == sensorType,
                cancellationToken).ConfigureAwait(false);
    }

    // Then, from version 3, the supported events of each supported notification type.
    private static async Task<ImmutableArray<IZWaveCommand>> InterviewNotificationAsync(ZWaveEndpoint endpoint, CancellationToken cancellationToken)
    {
        var reports = await GetSupportedAsync<NotificationSupportedReport>(endpoint, new NotificationSupportedGet(), cancellationToken).ConfigureAwait(false);
        return reports.IsEmpty || CommandEncoding.GetVersion(endpoint, ZWaveCommandClassId.Notification) < NotificationEventSupportedGet.MinimumVersion
            ? reports
            : await AddPerTypeReportsAsync(
                endpoint,
                reports,
                ((NotificationSupportedReport)reports[0]).GetSupportedNotificationTypes(),
                static notificationType => new NotificationEventSupportedGet { NotificationType = notificationType },
                static (NotificationEventSupportedReport report, NotificationType notificationType) => report.NotificationType == notificationType,
                cancellationToken).ConfigureAwait(false);
    }

    // Appends the report of each type to the supported reports; a missing one is left out.
    private static async Task<ImmutableArray<IZWaveCommand>> AddPerTypeReportsAsync<TType, TReport>(
        ZWaveEndpoint endpoint,
        ImmutableArray<IZWaveCommand> reports,
        ImmutableArray<TType> types,
        Func<TType, IZWaveCommand> createGet,
        Func<TReport, TType, bool> isOfType,
        CancellationToken cancellationToken)
        where TReport : class, IZWaveCommand<TReport>
    {
        var builder = reports.ToBuilder();
        foreach (var type in types)
        {
            var report = await endpoint.GetOrNullAsync<TReport>(createGet(type), candidate => isOfType(candidate, type), cancellationToken).ConfigureAwait(false);
            if (report is not null)
            {
                builder.Add(report);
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

        var report = await endpoint.GetOrNullAsync<TReport>(request, null, cancellationToken).ConfigureAwait(false);
        return report is null ? [] : [report];
    }
}
