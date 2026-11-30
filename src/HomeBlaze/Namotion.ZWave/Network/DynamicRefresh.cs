using Microsoft.Extensions.Logging;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Network;

/// <summary>
/// Reads the current values of a node, once per connection in the interview and on request: Basic (see
/// <see cref="BasicRefresh"/>), switches, battery, sensors, meters, sensor alarms and notification states, per endpoint,
/// in the types and scales of the capability reports. The reports reach consumers as
/// <see cref="ZWaveNode.CommandReceived"/> like any other; a missing report is ignored.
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
            await ReadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is ZWaveTransmitException or ZWaveTimeoutException or ZWaveControllerException)
        {
            network.Logger.TryLog(LogLevel.Warning, exception, "Reading the current values of node {NodeId} failed; reports keep them current from now on.", node.Id);
        }
    }

    /// <summary>
    /// Reads the values while the node is kept awake, so that a sleeping node is not sent back to sleep between the
    /// requests, which wait for its wake-up. A transmission failure ends the refresh and is thrown.
    /// </summary>
    /// <exception cref="InvalidOperationException">A reinterview set aside an endpoint whose values were still to be read.</exception>
    /// <exception cref="ZWaveTransmitException">The node did not acknowledge a request.</exception>
    /// <exception cref="ZWaveTimeoutException">The controller did not answer in time.</exception>
    /// <exception cref="ZWaveControllerException">The controller rejected a request.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public async Task RunKeepingAwakeAsync(CancellationToken cancellationToken)
    {
        var keepAwake = await NodeKeepAwake.AcquireAsync(network, node).ConfigureAwait(false);
        await using (keepAwake.ConfigureAwait(false))
        {
            await ReadAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    // A reinterview may set an endpoint aside while an earlier one is read; its emptied state would read nothing.
    private async Task ReadAsync(CancellationToken cancellationToken)
    {
        foreach (var endpoint in node.Endpoints)
        {
            CommandEncoding.ThrowIfNotAvailable(endpoint);
            foreach (var commandClass in endpoint.State.Supported.Keys.Order().ToArray())
            {
                await RefreshAsync(endpoint, commandClass, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static Task RefreshAsync(ZWaveEndpoint endpoint, ZWaveCommandClassId commandClass, CancellationToken cancellationToken) => commandClass switch
    {
        ZWaveCommandClassId.SensorBinary => RefreshSensorBinaryAsync(endpoint, cancellationToken),
        ZWaveCommandClassId.SensorMultilevel => RefreshSensorMultilevelAsync(endpoint, cancellationToken),
        ZWaveCommandClassId.Meter => RefreshMeterAsync(endpoint, cancellationToken),
        ZWaveCommandClassId.SensorAlarm => RefreshSensorAlarmAsync(endpoint, cancellationToken),
        ZWaveCommandClassId.Notification => NotificationRefresh.RunAsync(endpoint, cancellationToken),
        _ => RefreshWithSingleGetAsync(endpoint, commandClass, cancellationToken)
    };

    private static Task RefreshWithSingleGetAsync(ZWaveEndpoint endpoint, ZWaveCommandClassId commandClass, CancellationToken cancellationToken) => commandClass switch
    {
        ZWaveCommandClassId.Basic => BasicRefresh.RunAsync(endpoint, cancellationToken),
        ZWaveCommandClassId.SwitchBinary => endpoint.GetOrNullAsync<SwitchBinaryReport>(new SwitchBinaryGet(), null, cancellationToken),
        ZWaveCommandClassId.SwitchMultilevel => endpoint.GetOrNullAsync<SwitchMultilevelReport>(new SwitchMultilevelGet(), null, cancellationToken),
        ZWaveCommandClassId.Battery => endpoint.GetOrNullAsync<BatteryReport>(new BatteryGet(), null, cancellationToken),
        _ => Task.CompletedTask
    };

    private static async Task RefreshSensorBinaryAsync(ZWaveEndpoint endpoint, CancellationToken cancellationToken)
    {
        if (endpoint.SensorBinary.Supported is not { } supported)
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
    private static async Task RefreshSensorMultilevelAsync(ZWaveEndpoint endpoint, CancellationToken cancellationToken)
    {
        var api = endpoint.SensorMultilevel;
        if (api.SupportedSensors is not { } supported)
        {
            await endpoint.GetOrNullAsync<SensorMultilevelReport>(new SensorMultilevelGet(), null, cancellationToken).ConfigureAwait(false);
            return;
        }

        foreach (var sensorType in TypeQueries.SelectDefined(supported.GetSupportedSensorTypes()))
        {
            var scales = api.FindSupportedScales(sensorType)?.GetSupportedScales() ?? [];
            var scale = scales.Where(candidate => candidate <= MaximumSensorMultilevelScale).Cast<byte?>().FirstOrDefault();
            await endpoint.GetOrNullAsync<SensorMultilevelReport>(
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
            await endpoint.GetOrNullAsync<MeterReport>(new MeterGet(), null, cancellationToken).ConfigureAwait(false);
            return;
        }

        var maximumScale = MeterApi.GetMaximumScale(CommandEncoding.GetInterviewVersion(endpoint, ZWaveCommandClassId.Meter));
        foreach (var scale in supported.GetSupportedScales().Where(scale => scale <= maximumScale))
        {
            await endpoint.GetOrNullAsync<MeterReport>(api.CreateGet(scale), report => report.Scale == scale, cancellationToken).ConfigureAwait(false);
        }
    }

    // Sensor Alarm Get needs a type, so nothing is read without the supported types.
    private static async Task RefreshSensorAlarmAsync(ZWaveEndpoint endpoint, CancellationToken cancellationToken)
    {
        if (endpoint.SensorAlarm.Supported is not { } supported)
        {
            return;
        }

        foreach (var sensorType in TypeQueries.Select(supported.GetSupportedSensorTypes()))
        {
            await endpoint.GetOrNullAsync<SensorAlarmReport>(new SensorAlarmGet { SensorType = sensorType }, report => report.SensorType == sensorType, cancellationToken).ConfigureAwait(false);
        }
    }
}
