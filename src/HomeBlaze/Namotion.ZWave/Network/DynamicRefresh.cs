using Microsoft.Extensions.Logging;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Network;

/// <summary>
/// Reads the current values of a node, once per connection in the interview and on request: Basic (see
/// <see cref="BasicRefresh"/>), switches, battery, sensors, meters, sensor alarms and notification states, per endpoint,
/// in the types and scales of the capability reports, and after these typed values of every endpoint, the setpoints and
/// color components of the supported reports, which are read first where the capability reports lack them (see
/// <see cref="KeyedValueReads"/>), and for every other supported command class the parameterless Gets whose reports carry
/// values, where the endpoint's version has them (see <see cref="ValueReportGets"/>). The reports reach consumers as
/// <see cref="ZWaveNode.CommandReceived"/> like any other; a missing report is ignored.
/// </summary>
/// <param name="network">The network.</param>
/// <param name="node">The node.</param>
/// <param name="readsMissingSupportedReports">
/// Whether a supported report of setpoints or color components that the capability reports lack is read; false for the
/// refresh of an interview that asked for it already.
/// </param>
internal sealed class DynamicRefresh(ZWaveNetwork network, ZWaveNode node, bool readsMissingSupportedReports)
{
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

    // A reinterview may set an endpoint aside while it or another one is read. Every value to read is decided from the
    // one state read here, so the next Get then throws instead of the values being skipped because the state was emptied.
    private async Task ReadAsync(CancellationToken cancellationToken)
    {
        List<(ZWaveEndpoint Endpoint, EndpointState State, ZWaveCommandClassId CommandClass)>? withoutTypedRefresh = null;
        foreach (var endpoint in node.Endpoints)
        {
            var state = CommandEncoding.GetAvailableState(endpoint);
            foreach (var commandClass in state.Supported.Keys.Order())
            {
                if (RefreshTypedAsync(endpoint, state, commandClass, cancellationToken) is { } refresh)
                {
                    await refresh.ConfigureAwait(false);
                }
                else if (HasValueReads(state, commandClass))
                {
                    (withoutTypedRefresh ??= []).Add((endpoint, state, commandClass));
                }
            }
        }

        // After the typed values of every endpoint, which matter more while a sleeping node is awake for a few frames only.
        if (withoutTypedRefresh is not null)
        {
            foreach (var (endpoint, state, commandClass) in withoutTypedRefresh)
            {
                await (KeyedValueReads.RefreshAsync(network, endpoint, state, commandClass, cancellationToken) ?? RefreshValueReportsAsync(endpoint, state, commandClass, cancellationToken)).ConfigureAwait(false);
            }
        }
    }

    private bool HasValueReads(EndpointState state, ZWaveCommandClassId commandClass) => KeyedValueReads.Has(commandClass)
        ? readsMissingSupportedReports || !KeyedValueReads.IsSupportedReportMissing(state, commandClass)
        : !ValueReportGets.Get(commandClass).IsEmpty;

    // Null for a command class without a typed refresh.
    private static Task? RefreshTypedAsync(ZWaveEndpoint endpoint, EndpointState state, ZWaveCommandClassId commandClass, CancellationToken cancellationToken) => commandClass switch
    {
        ZWaveCommandClassId.SensorBinary => SensorRefresh.RunBinaryAsync(endpoint, state, cancellationToken),
        ZWaveCommandClassId.SensorMultilevel => SensorRefresh.RunMultilevelAsync(endpoint, state, cancellationToken),
        ZWaveCommandClassId.Meter => RefreshMeterAsync(endpoint, state, cancellationToken),
        ZWaveCommandClassId.SensorAlarm => SensorRefresh.RunAlarmAsync(endpoint, state, cancellationToken),
        ZWaveCommandClassId.Notification => NotificationRefresh.RunAsync(endpoint, state, cancellationToken),
        _ => RefreshWithSingleGetAsync(endpoint, state, commandClass, cancellationToken)
    };

    // A command class with a typed refresh is not read through ValueReportGets, so Battery Health is not read on refresh.
    private static Task? RefreshWithSingleGetAsync(ZWaveEndpoint endpoint, EndpointState state, ZWaveCommandClassId commandClass, CancellationToken cancellationToken) => commandClass switch
    {
        ZWaveCommandClassId.Basic => BasicRefresh.RunAsync(endpoint, state, cancellationToken),
        ZWaveCommandClassId.SwitchBinary => endpoint.GetOrNullAsync<SwitchBinaryReport>(new SwitchBinaryGet(), null, cancellationToken),
        ZWaveCommandClassId.SwitchMultilevel => endpoint.GetOrNullAsync<SwitchMultilevelReport>(new SwitchMultilevelGet(), null, cancellationToken),
        ZWaveCommandClassId.Battery => endpoint.GetOrNullAsync<BatteryReport>(new BatteryGet(), null, cancellationToken),
        _ => null
    };

    // A Get that the endpoint's version of the command class does not have yet is skipped.
    private static async Task RefreshValueReportsAsync(ZWaveEndpoint endpoint, EndpointState state, ZWaveCommandClassId commandClass, CancellationToken cancellationToken)
    {
        var version = CommandEncoding.GetInterviewVersion(state, commandClass);
        foreach (var get in ValueReportGets.Get(commandClass))
        {
            if (get.MinimumVersion <= version)
            {
                await get.ReadAsync(endpoint, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    // A scale the endpoint's version cannot carry is skipped.
    private static async Task RefreshMeterAsync(ZWaveEndpoint endpoint, EndpointState state, CancellationToken cancellationToken)
    {
        if (state.GetCapabilityReport<MeterSupportedReport>() is not { } supported)
        {
            await endpoint.GetOrNullAsync<MeterReport>(new MeterGet(), null, cancellationToken).ConfigureAwait(false);
            return;
        }

        var maximumScale = MeterApi.GetMaximumScale(CommandEncoding.GetInterviewVersion(state, ZWaveCommandClassId.Meter));
        foreach (var scale in supported.GetSupportedScales().Where(scale => scale <= maximumScale))
        {
            await endpoint.GetOrNullAsync<MeterReport>(endpoint.Meter.CreateGet(scale), report => report.Scale == scale, cancellationToken).ConfigureAwait(false);
        }
    }
}
