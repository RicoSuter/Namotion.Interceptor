using Microsoft.Extensions.Logging;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Network;

/// <summary>
/// Reads the current values of a node once per connection: switches, battery, sensors, meters and sensor alarms, per
/// endpoint, in the types and scales of the capability reports. The reports reach consumers as
/// <see cref="ZWaveNode.CommandReceived"/> like any other; a missing report is ignored. Notifications are pushed by the
/// devices and not read.
/// </summary>
internal sealed class DynamicRefresh(ZWaveNetwork network, ZWaveNode node)
{
    private const byte MaximumSensorMultilevelScale = 3;

    /// <summary>
    /// Reads the values. A transmission failure ends the refresh with a Warning instead of throwing.
    /// </summary>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            foreach (var endpoint in node.Endpoints)
            {
                foreach (var commandClass in endpoint.State.Supported.Keys.Order().ToArray())
                {
                    await RefreshAsync(endpoint, commandClass, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (Exception exception) when (exception is ZWaveTransmitException or ZWaveTimeoutException or ZWaveControllerException)
        {
            network.Logger.TryLog(LogLevel.Warning, exception, "Reading the current values of node {NodeId} failed; reports keep them current from now on.", node.Id);
        }
    }

    private static Task RefreshAsync(ZWaveEndpoint endpoint, ZWaveCommandClassId commandClass, CancellationToken cancellationToken) => commandClass switch
    {
        ZWaveCommandClassId.SwitchBinary => GetAsync<SwitchBinaryReport>(endpoint, new SwitchBinaryGet(), null, cancellationToken),
        ZWaveCommandClassId.SwitchMultilevel => GetAsync<SwitchMultilevelReport>(endpoint, new SwitchMultilevelGet(), null, cancellationToken),
        ZWaveCommandClassId.Battery => GetAsync<BatteryReport>(endpoint, new BatteryGet(), null, cancellationToken),
        ZWaveCommandClassId.SensorBinary => RefreshSensorBinaryAsync(endpoint, cancellationToken),
        ZWaveCommandClassId.SensorMultilevel => RefreshSensorMultilevelAsync(endpoint, cancellationToken),
        ZWaveCommandClassId.Meter => RefreshMeterAsync(endpoint, cancellationToken),
        ZWaveCommandClassId.SensorAlarm => RefreshSensorAlarmAsync(endpoint, cancellationToken),
        _ => Task.CompletedTask
    };

    private static async Task RefreshSensorBinaryAsync(ZWaveEndpoint endpoint, CancellationToken cancellationToken)
    {
        if (endpoint.SensorBinary.Supported is not { } supported)
        {
            await GetAsync<SensorBinaryReport>(endpoint, new SensorBinaryGet(), null, cancellationToken).ConfigureAwait(false);
            return;
        }

        foreach (var sensorType in supported.GetSupportedSensorTypes())
        {
            await GetAsync<SensorBinaryReport>(
                endpoint,
                new SensorBinaryGet { SensorType = sensorType },
                report => report.SensorType is null || report.SensorType == sensorType,
                cancellationToken).ConfigureAwait(false);
        }
    }

    // Each supported type in its first supported scale that Multilevel Sensor Get can carry.
    private static async Task RefreshSensorMultilevelAsync(ZWaveEndpoint endpoint, CancellationToken cancellationToken)
    {
        var api = endpoint.SensorMultilevel;
        if (api.SupportedSensors is not { } supported)
        {
            await GetAsync<SensorMultilevelReport>(endpoint, new SensorMultilevelGet(), null, cancellationToken).ConfigureAwait(false);
            return;
        }

        foreach (var sensorType in supported.GetSupportedSensorTypes())
        {
            var scales = api.FindSupportedScales(sensorType)?.GetSupportedScales() ?? [];
            var scale = scales.Where(candidate => candidate <= MaximumSensorMultilevelScale).Cast<byte?>().FirstOrDefault();
            await GetAsync<SensorMultilevelReport>(
                endpoint,
                new SensorMultilevelGet { SensorType = sensorType, Scale = scale },
                report => report.SensorType == sensorType,
                cancellationToken).ConfigureAwait(false);
        }
    }

    // A scale the endpoint's version cannot carry is skipped.
    private static async Task RefreshMeterAsync(ZWaveEndpoint endpoint, CancellationToken cancellationToken)
    {
        var api = endpoint.Meter;
        if (api.Supported is not { } supported)
        {
            await GetAsync<MeterReport>(endpoint, new MeterGet(), null, cancellationToken).ConfigureAwait(false);
            return;
        }

        var maximumScale = MeterApi.GetMaximumScale(CommandEncoding.GetVersion(endpoint, ZWaveCommandClassId.Meter));
        foreach (var scale in supported.GetSupportedScales().Where(scale => scale <= maximumScale))
        {
            await GetAsync<MeterReport>(endpoint, api.CreateGet(scale), report => report.Scale == scale, cancellationToken).ConfigureAwait(false);
        }
    }

    // Sensor Alarm Get needs a type, so nothing is read without the supported types.
    private static async Task RefreshSensorAlarmAsync(ZWaveEndpoint endpoint, CancellationToken cancellationToken)
    {
        if (endpoint.SensorAlarm.Supported is not { } supported)
        {
            return;
        }

        foreach (var sensorType in supported.GetSupportedSensorTypes())
        {
            await GetAsync<SensorAlarmReport>(endpoint, new SensorAlarmGet { SensorType = sensorType }, report => report.SensorType == sensorType, cancellationToken).ConfigureAwait(false);
        }
    }

    private static Task GetAsync<TReport>(ZWaveEndpoint endpoint, IZWaveCommand request, Func<TReport, bool>? predicate, CancellationToken cancellationToken)
        where TReport : class, IZWaveCommand<TReport> =>
        InterviewRequests.GetOrNullAsync(endpoint, request, predicate, cancellationToken);
}
