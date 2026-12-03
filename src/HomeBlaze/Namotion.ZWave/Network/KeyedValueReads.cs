using System.Collections.Immutable;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Network;

/// <summary>
/// The value reports whose Get names a key: the setpoint types of Thermostat Setpoint and Humidity Control Setpoint and
/// the color components of Color Switch. The interview reads the keys the endpoint supports, and the refresh sends one
/// Get per key; without the supported report, nothing is read.
/// </summary>
internal static class KeyedValueReads
{
    // From this version on, the specification allows interpretation A of the Thermostat Setpoint bit mask only.
    private const byte ThermostatSetpointSingleInterpretationVersion = 3;

    /// <summary>Gets whether the command class has keyed value reports.</summary>
    public static bool Has(ZWaveCommandClassId commandClass)
        => commandClass is ZWaveCommandClassId.ThermostatSetpoint or ZWaveCommandClassId.SwitchColor or ZWaveCommandClassId.HumidityControlSetpoint;

    /// <summary>
    /// Returns the capability reports of a command class with keyed value reports: its supported report, for Thermostat
    /// Setpoint versions 1 and 2 one in interpretation A of the setpoint types the node supports; null for another command
    /// class.
    /// </summary>
    /// <exception cref="ZWaveTimeoutException">The controller did not answer in time.</exception>
    /// <exception cref="ZWaveTransmitException">The node did not acknowledge a command.</exception>
    /// <exception cref="ZWaveControllerException">The controller rejected a request.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public static Task<ImmutableArray<IZWaveCommand>>? InterviewAsync(ZWaveEndpoint endpoint, ZWaveCommandClassId commandClass, CancellationToken cancellationToken) => commandClass switch
    {
        ZWaveCommandClassId.ThermostatSetpoint => InterviewThermostatSetpointAsync(endpoint, cancellationToken),
        ZWaveCommandClassId.SwitchColor => SupportedReportsInterview.GetSupportedAsync<SwitchColorSupportedReport>(endpoint, new SwitchColorSupportedGet(), cancellationToken),
        ZWaveCommandClassId.HumidityControlSetpoint => SupportedReportsInterview.GetSupportedAsync<HumidityControlSetpointSupportedReport>(endpoint, new HumidityControlSetpointSupportedGet(), cancellationToken),
        _ => null
    };

    /// <summary>Sends one Get per key of the supported report; null for a command class without keyed value reports.</summary>
    /// <exception cref="InvalidOperationException">A reinterview set the endpoint aside.</exception>
    /// <exception cref="ZWaveTransmitException">The node did not acknowledge a request.</exception>
    /// <exception cref="ZWaveTimeoutException">The controller did not answer in time.</exception>
    /// <exception cref="ZWaveControllerException">The controller rejected a request.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public static Task? RefreshAsync(ZWaveEndpoint endpoint, EndpointState state, ZWaveCommandClassId commandClass, CancellationToken cancellationToken) => commandClass switch
    {
        ZWaveCommandClassId.ThermostatSetpoint => RefreshPerKeyAsync(
            endpoint,
            state.GetCapabilityReport<ThermostatSetpointSupportedReport>()?.GetSupportedSetpointTypes(),
            static setpointType => new ThermostatSetpointGet { SetpointType = setpointType },
            static (ThermostatSetpointReport report, ThermostatSetpointSetpointType setpointType) => report.SetpointType == setpointType,
            cancellationToken),
        ZWaveCommandClassId.SwitchColor => RefreshPerKeyAsync(
            endpoint,
            state.GetCapabilityReport<SwitchColorSupportedReport>()?.GetSupportedColorComponents(),
            static component => new SwitchColorGet { ColorComponentId = component },
            static (SwitchColorReport report, byte component) => report.ColorComponentId == component,
            cancellationToken),
        ZWaveCommandClassId.HumidityControlSetpoint => RefreshPerKeyAsync(
            endpoint,
            state.GetCapabilityReport<HumidityControlSetpointSupportedReport>()?.GetSupportedSetpointTypes(),
            static setpointType => new HumidityControlSetpointGet { SetpointType = setpointType },
            static (HumidityControlSetpointReport report, HumidityControlSetpointSetpointType setpointType) => report.SetpointType == setpointType,
            cancellationToken),
        _ => null
    };

    // Nodes of versions 1 and 2 set the bits of their setpoint types in interpretation A or B. A type of the version that
    // both interpretations give is supported; each one that only one gives is confirmed with a Get of it, one at a time as
    // the specification recommends for these versions. The confirmed types replace the node's report in interpretation A,
    // so that the refresh and the node cache read them alike for every version.
    private static async Task<ImmutableArray<IZWaveCommand>> InterviewThermostatSetpointAsync(ZWaveEndpoint endpoint, CancellationToken cancellationToken)
    {
        var reports = await SupportedReportsInterview.GetSupportedAsync<ThermostatSetpointSupportedReport>(endpoint, new ThermostatSetpointSupportedGet(), cancellationToken).ConfigureAwait(false);
        var version = CommandEncoding.GetInterviewVersion(endpoint, ZWaveCommandClassId.ThermostatSetpoint);
        if (reports.IsEmpty || version >= ThermostatSetpointSingleInterpretationVersion)
        {
            return reports;
        }

        var supported = (ThermostatSetpointSupportedReport)reports[0];
        var maximum = ThermostatSetpointSupportedReport.GetMaximumSetpointType(version);
        var interpretationA = supported.GetSupportedSetpointTypes().Where(type => type <= maximum).ToList();
        var interpretationB = supported.GetSupportedSetpointTypesOfInterpretationB().Where(type => type <= maximum).ToList();
        var setpointTypes = interpretationA.Intersect(interpretationB).ToList();
        foreach (var setpointType in interpretationA.Union(interpretationB).Except(setpointTypes).Order().ToList())
        {
            // A node may answer the Get of a type it lacks with type 0 (not supported) instead of not answering.
            var report = await endpoint.GetOrNullAsync<ThermostatSetpointReport>(
                new ThermostatSetpointGet { SetpointType = setpointType },
                candidate => candidate.SetpointType == setpointType || candidate.SetpointType == ThermostatSetpointSetpointType.NotSupported,
                cancellationToken).ConfigureAwait(false);
            if (report?.SetpointType == setpointType)
            {
                setpointTypes.Add(setpointType);
            }
        }

        return [ThermostatSetpointSupportedReport.Create(setpointTypes)];
    }

    private static async Task RefreshPerKeyAsync<TKey, TReport>(
        ZWaveEndpoint endpoint,
        ImmutableArray<TKey>? keys,
        Func<TKey, IZWaveCommand> createGet,
        Func<TReport, TKey, bool> isOfKey,
        CancellationToken cancellationToken)
        where TReport : class, IZWaveCommand<TReport>
    {
        foreach (var key in keys ?? [])
        {
            await endpoint.GetOrNullAsync<TReport>(createGet(key), report => isOfKey(report, key), cancellationToken).ConfigureAwait(false);
        }
    }
}
