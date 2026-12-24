namespace Namotion.ZWave.CommandClasses;

/// <summary>Sensor Alarm of an endpoint.</summary>
public sealed class SensorAlarmApi : ZWaveCommandClassApi
{
    internal SensorAlarmApi(ZWaveEndpoint endpoint)
        : base(endpoint, ZWaveCommandClassId.SensorAlarm)
    {
    }

    /// <summary>Gets the supported sensor types the interview read, or null.</summary>
    public SensorAlarmSupportedReport? Supported => Endpoint.GetCapabilityReport<SensorAlarmSupportedReport>();

    /// <summary>Reads the alarm state of a sensor type; only a report of that type answers.</summary>
    /// <inheritdoc cref="ZWaveEndpoint.GetAsync{TReport}" path="/exception"/>
    public Task<SensorAlarmReport> GetAsync(byte sensorType, CancellationToken cancellationToken = default) =>
        Endpoint.GetAsync<SensorAlarmReport>(
            new SensorAlarmGet { SensorType = sensorType },
            report => report.SensorType == sensorType,
            cancellationToken);

    /// <summary>Reads the supported sensor types.</summary>
    /// <inheritdoc cref="ZWaveEndpoint.GetAsync{TReport}" path="/exception"/>
    public Task<SensorAlarmSupportedReport> GetSupportedAsync(CancellationToken cancellationToken = default) =>
        Endpoint.GetAsync<SensorAlarmSupportedReport>(new SensorAlarmSupportedGet(), cancellationToken: cancellationToken);
}
