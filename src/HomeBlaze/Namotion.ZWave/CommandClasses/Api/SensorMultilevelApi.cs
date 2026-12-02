using Namotion.ZWave.Network;

namespace Namotion.ZWave.CommandClasses;

/// <summary>Multilevel Sensor of an endpoint.</summary>
public sealed class SensorMultilevelApi : ZWaveCommandClassApi
{
    private const byte MinimumTypeVersion = 5;

    internal SensorMultilevelApi(ZWaveEndpoint endpoint)
        : base(endpoint, ZWaveCommandClassId.SensorMultilevel)
    {
    }

    /// <summary>Gets the supported sensor types the interview read (version 5), or null.</summary>
    public SensorMultilevelSupportedSensorReport? SupportedSensors => Endpoint.GetCapabilityReport<SensorMultilevelSupportedSensorReport>();

    /// <summary>Gets the supported scales of a sensor type the interview read (version 5), or null.</summary>
    public SensorMultilevelSupportedScaleReport? FindSupportedScales(SensorMultilevelSensorType sensorType) =>
        Endpoint.GetCapabilityReport<SensorMultilevelSupportedScaleReport>(report => report.SensorType == sensorType);

    /// <summary>
    /// Reads a value, of <paramref name="sensorType"/> in <paramref name="scale"/> when given; both need version 5. When a
    /// type is given, only a report of that type answers.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="scale"/> is given without <paramref name="sensorType"/>; thrown before anything is queued.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A type is given and the endpoint reported a Multilevel Sensor version below 5; thrown before anything is queued.</exception>
    /// <inheritdoc cref="ZWaveEndpoint.GetAsync{TReport}" path="/exception"/>
    public Task<SensorMultilevelReport> GetAsync(SensorMultilevelSensorType? sensorType = null, byte? scale = null, CancellationToken cancellationToken = default)
    {
        if (scale is not null && sensorType is null)
        {
            throw new ArgumentException("A scale needs a sensor type.", nameof(scale));
        }

        // An older version would drop the type silently and answer with its default sensor.
        if (sensorType is not null && CommandEncoding.GetEncodingVersion(Endpoint, CommandClass) < MinimumTypeVersion)
        {
            throw new ArgumentOutOfRangeException(nameof(sensorType), sensorType, "Multilevel Sensor Get with a sensor type exists from command class version 5.");
        }

        return Endpoint.GetAsync<SensorMultilevelReport>(
            new SensorMultilevelGet { SensorType = sensorType, Scale = scale },
            report => sensorType is null || report.SensorType == sensorType,
            cancellationToken);
    }

    /// <summary>Reads the supported sensor types (version 5).</summary>
    /// <inheritdoc cref="ZWaveEndpoint.GetAsync{TReport}" path="/exception"/>
    public Task<SensorMultilevelSupportedSensorReport> GetSupportedSensorsAsync(CancellationToken cancellationToken = default) =>
        Endpoint.GetAsync<SensorMultilevelSupportedSensorReport>(new SensorMultilevelSupportedGetSensor(), cancellationToken: cancellationToken);

    /// <summary>Reads the supported scales of a sensor type (version 5).</summary>
    /// <inheritdoc cref="ZWaveEndpoint.GetAsync{TReport}" path="/exception"/>
    public Task<SensorMultilevelSupportedScaleReport> GetSupportedScalesAsync(SensorMultilevelSensorType sensorType, CancellationToken cancellationToken = default) =>
        Endpoint.GetAsync<SensorMultilevelSupportedScaleReport>(
            new SensorMultilevelSupportedGetScale { SensorType = sensorType },
            report => report.SensorType == sensorType,
            cancellationToken);
}
