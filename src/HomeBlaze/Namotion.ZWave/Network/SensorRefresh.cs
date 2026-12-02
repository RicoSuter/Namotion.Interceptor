using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Network;

/// <summary>
/// Reads the current sensor values of an endpoint, for the dynamic part of the interview, in the types and scales of the
/// capability reports of the given state; a missing report is ignored.
/// </summary>
internal static class SensorRefresh
{
    private const byte MaximumSensorMultilevelScale = 3;

    public static async Task RunBinaryAsync(ZWaveEndpoint endpoint, EndpointState state, CancellationToken cancellationToken)
    {
        if (state.GetCapabilityReport<SensorBinarySupportedSensorReport>() is not { } supported)
        {
            await endpoint.GetOrNullAsync<SensorBinaryReport>(new SensorBinaryGet(), null, cancellationToken).ConfigureAwait(false);
            return;
        }

        foreach (var sensorType in TypeQueries.Select(supported.GetSupportedSensorTypes()))
        {
            await endpoint.GetOrNullAsync<SensorBinaryReport>(
                new SensorBinaryGet { SensorType = sensorType },
                report => report.SensorType is null || report.SensorType == sensorType,
                cancellationToken).ConfigureAwait(false);
        }
    }

    // Each supported type in its first supported scale that Multilevel Sensor Get can carry.
    public static async Task RunMultilevelAsync(ZWaveEndpoint endpoint, EndpointState state, CancellationToken cancellationToken)
    {
        if (state.GetCapabilityReport<SensorMultilevelSupportedSensorReport>() is not { } supported)
        {
            await endpoint.GetOrNullAsync<SensorMultilevelReport>(new SensorMultilevelGet(), null, cancellationToken).ConfigureAwait(false);
            return;
        }

        foreach (var sensorType in TypeQueries.SelectDefined(supported.GetSupportedSensorTypes()))
        {
            var scales = state.GetCapabilityReport<SensorMultilevelSupportedScaleReport>(report => report.SensorType == sensorType)?.GetSupportedScales() ?? [];
            var scale = scales.Where(candidate => candidate <= MaximumSensorMultilevelScale).Cast<byte?>().FirstOrDefault();
            await endpoint.GetOrNullAsync<SensorMultilevelReport>(
                new SensorMultilevelGet { SensorType = sensorType, Scale = scale },
                report => report.SensorType == sensorType,
                cancellationToken).ConfigureAwait(false);
        }
    }

    // Sensor Alarm Get needs a type, so nothing is read without the supported types.
    public static async Task RunAlarmAsync(ZWaveEndpoint endpoint, EndpointState state, CancellationToken cancellationToken)
    {
        if (state.GetCapabilityReport<SensorAlarmSupportedReport>() is not { } supported)
        {
            return;
        }

        foreach (var sensorType in TypeQueries.Select(supported.GetSupportedSensorTypes()))
        {
            await endpoint.GetOrNullAsync<SensorAlarmReport>(new SensorAlarmGet { SensorType = sensorType }, report => report.SensorType == sensorType, cancellationToken).ConfigureAwait(false);
        }
    }
}
