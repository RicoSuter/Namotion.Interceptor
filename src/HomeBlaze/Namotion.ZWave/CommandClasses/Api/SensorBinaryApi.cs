namespace Namotion.ZWave.CommandClasses;

/// <summary>Binary Sensor of an endpoint.</summary>
public sealed class SensorBinaryApi : ZWaveCommandClassApi
{
    internal SensorBinaryApi(ZWaveEndpoint endpoint)
        : base(endpoint, ZWaveCommandClassId.SensorBinary)
    {
    }

    /// <summary>Gets the supported sensor types the interview read (version 2), or null.</summary>
    public SensorBinarySupportedSensorReport? Supported => Endpoint.GetCapabilityReport<SensorBinarySupportedSensorReport>();

    /// <summary>
    /// Reads the sensor state, of <paramref name="sensorType"/> when given; the type is sent from version 2. A report that
    /// names another type does not answer it, a report without a type does.
    /// </summary>
    /// <inheritdoc cref="ZWaveEndpoint.GetAsync{TReport}" path="/exception"/>
    public Task<SensorBinaryReport> GetAsync(byte? sensorType = null, CancellationToken cancellationToken = default) =>
        Endpoint.GetAsync<SensorBinaryReport>(
            new SensorBinaryGet { SensorType = sensorType },
            report => sensorType is null || report.SensorType is null || report.SensorType == sensorType,
            cancellationToken);

    /// <summary>Reads the supported sensor types (version 2).</summary>
    /// <inheritdoc cref="ZWaveEndpoint.GetAsync{TReport}" path="/exception"/>
    public Task<SensorBinarySupportedSensorReport> GetSupportedAsync(CancellationToken cancellationToken = default) =>
        Endpoint.GetAsync<SensorBinarySupportedSensorReport>(new SensorBinarySupportedGetSensor(), cancellationToken: cancellationToken);
}
