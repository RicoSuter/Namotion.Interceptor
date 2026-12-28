using System.Collections.Immutable;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Network;

/// <summary>
/// The static part of the command classes with supported reports, such as the sensor types of Multilevel Sensor or the
/// scales of Meter; a report missing or not in the endpoint's version is left out.
/// </summary>
internal static class SupportedReportsInterview
{
    /// <summary>
    /// Returns the capability reports of a command class of the endpoint: its supported report and, for Multilevel Sensor
    /// and Notification, the report of each supported type, for Thermostat Setpoint, Color Switch and Humidity Control
    /// Setpoint those of <see cref="KeyedValueReads"/>; none for a command class without a static part.
    /// </summary>
    /// <exception cref="ZWaveTimeoutException">The controller did not answer in time.</exception>
    /// <exception cref="ZWaveTransmitException">The node did not acknowledge a command.</exception>
    /// <exception cref="ZWaveControllerException">The controller rejected a request.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public static Task<ImmutableArray<IZWaveCommand>> RunAsync(ZWaveEndpoint endpoint, ZWaveCommandClassId commandClass, CancellationToken cancellationToken) => commandClass switch
    {
        ZWaveCommandClassId.SwitchMultilevel => GetSupportedAsync<SwitchMultilevelSupportedReport>(endpoint, new SwitchMultilevelSupportedGet(), cancellationToken),
        ZWaveCommandClassId.SensorBinary => GetSupportedAsync<SensorBinarySupportedSensorReport>(endpoint, new SensorBinarySupportedGetSensor(), cancellationToken),
        ZWaveCommandClassId.SensorMultilevel => InterviewSensorMultilevelAsync(endpoint, cancellationToken),
        ZWaveCommandClassId.Meter => GetSupportedAsync<MeterSupportedReport>(endpoint, new MeterSupportedGet(), cancellationToken),
        ZWaveCommandClassId.Notification => InterviewNotificationAsync(endpoint, cancellationToken),
        ZWaveCommandClassId.SensorAlarm => GetSupportedAsync<SensorAlarmSupportedReport>(endpoint, new SensorAlarmSupportedGet(), cancellationToken),
        ZWaveCommandClassId.CentralScene => GetSupportedAsync<CentralSceneSupportedReport>(endpoint, new CentralSceneSupportedGet(), cancellationToken),
        _ => KeyedValueReads.InterviewAsync(endpoint, commandClass, cancellationToken) ?? Task.FromResult(ImmutableArray<IZWaveCommand>.Empty)
    };

    // Then the supported scales of each supported sensor type this library defines, up to the limit.
    private static async Task<ImmutableArray<IZWaveCommand>> InterviewSensorMultilevelAsync(ZWaveEndpoint endpoint, CancellationToken cancellationToken)
    {
        var reports = await GetSupportedAsync<SensorMultilevelSupportedSensorReport>(endpoint, new SensorMultilevelSupportedGetSensor(), cancellationToken).ConfigureAwait(false);
        return reports.IsEmpty
            ? reports
            : await AddPerTypeReportsAsync(
                endpoint,
                reports,
                TypeQueries.SelectDefined(((SensorMultilevelSupportedSensorReport)reports[0]).GetSupportedSensorTypes()),
                static sensorType => new SensorMultilevelSupportedGetScale { SensorType = sensorType },
                static (SensorMultilevelSupportedScaleReport report, SensorMultilevelSensorType sensorType) => report.SensorType == sensorType,
                cancellationToken).ConfigureAwait(false);
    }

    // Then, from version 3, the supported events of each supported notification type this library defines, up to the limit.
    private static async Task<ImmutableArray<IZWaveCommand>> InterviewNotificationAsync(ZWaveEndpoint endpoint, CancellationToken cancellationToken)
    {
        var reports = await GetSupportedAsync<NotificationSupportedReport>(endpoint, new NotificationSupportedGet(), cancellationToken).ConfigureAwait(false);
        return reports.IsEmpty || CommandEncoding.GetInterviewVersion(endpoint, ZWaveCommandClassId.Notification) < NotificationEventSupportedGet.MinimumVersion
            ? reports
            : await AddPerTypeReportsAsync(
                endpoint,
                reports,
                TypeQueries.SelectDefined(((NotificationSupportedReport)reports[0]).GetSupportedNotificationTypes()),
                static notificationType => new NotificationEventSupportedGet { NotificationType = notificationType },
                static (NotificationEventSupportedReport report, NotificationType notificationType) => report.NotificationType == notificationType,
                cancellationToken).ConfigureAwait(false);
    }

    // Appends the report of each type to the supported reports; a missing one is left out.
    private static async Task<ImmutableArray<IZWaveCommand>> AddPerTypeReportsAsync<TType, TReport>(
        ZWaveEndpoint endpoint,
        ImmutableArray<IZWaveCommand> reports,
        IEnumerable<TType> types,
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

    /// <summary>Gets the supported report; empty when the endpoint's version has no such Get or the report is missing.</summary>
    /// <exception cref="ZWaveTimeoutException">The controller did not answer in time.</exception>
    /// <exception cref="ZWaveTransmitException">The node did not acknowledge a command.</exception>
    /// <exception cref="ZWaveControllerException">The controller rejected a request.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public static async Task<ImmutableArray<IZWaveCommand>> GetSupportedAsync<TReport>(ZWaveEndpoint endpoint, IZWaveCommand request, CancellationToken cancellationToken)
        where TReport : class, IZWaveCommand<TReport>
    {
        if (CommandEncoding.GetInterviewVersion(endpoint, TReport.CommandClassId) < TReport.MinimumVersion)
        {
            return [];
        }

        var report = await endpoint.GetOrNullAsync<TReport>(request, null, cancellationToken).ConfigureAwait(false);
        return report is null ? [] : [report];
    }
}
