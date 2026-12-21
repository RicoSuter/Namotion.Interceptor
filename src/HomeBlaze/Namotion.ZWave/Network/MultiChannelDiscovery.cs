using System.Collections.Frozen;
using System.Collections.Immutable;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Network;

/// <summary>An endpoint found by <see cref="MultiChannelDiscovery"/>; device classes 0 are not known.</summary>
internal sealed record DiscoveredEndpoint(byte Index, byte GenericDeviceClass, byte SpecificDeviceClass, ZWaveCommandClassList CommandClasses);

/// <summary>
/// Finds the individual Multi Channel endpoints of a node, one at a time, in the node's Multi Channel version: no End Point
/// Find and no aggregated endpoints.
/// </summary>
internal static class MultiChannelDiscovery
{
    // The application command classes of SDS13781 as zwave-js lists them, without Central Scene, whose endpoint interview
    // zwave-js skips. Version 1 asks only these for instances: management command classes such as Manufacturer Specific,
    // Version, Wake Up, Association or Battery belong to the root device.
    private static readonly FrozenSet<ZWaveCommandClassId> ApplicationCommandClasses =
    [
        ZWaveCommandClassId.SensorAlarm, ZWaveCommandClassId.SilenceAlarm, ZWaveCommandClassId.SwitchAll, ZWaveCommandClassId.Antitheft,
        ZWaveCommandClassId.BarrierOperator, ZWaveCommandClassId.Basic, ZWaveCommandClassId.BasicTariffInfo, ZWaveCommandClassId.BasicWindowCovering,
        ZWaveCommandClassId.SensorBinary, ZWaveCommandClassId.SwitchBinary, ZWaveCommandClassId.SwitchToggleBinary, ZWaveCommandClassId.ClimateControlSchedule,
        ZWaveCommandClassId.Clock, ZWaveCommandClassId.SwitchColor, ZWaveCommandClassId.Configuration, ZWaveCommandClassId.ControllerReplication,
        ZWaveCommandClassId.DcpConfig, ZWaveCommandClassId.DcpMonitor, ZWaveCommandClassId.DoorLock, ZWaveCommandClassId.DoorLockLogging,
        ZWaveCommandClassId.EnergyProduction, ZWaveCommandClassId.EntryControl, ZWaveCommandClassId.GenericSchedule, ZWaveCommandClassId.GeographicLocation,
        ZWaveCommandClassId.HrvStatus, ZWaveCommandClassId.HrvControl, ZWaveCommandClassId.HumidityControlMode, ZWaveCommandClassId.HumidityControlOperatingState,
        ZWaveCommandClassId.HumidityControlSetpoint, ZWaveCommandClassId.IrRepeater, ZWaveCommandClassId.Irrigation, ZWaveCommandClassId.Language,
        ZWaveCommandClassId.Lock, ZWaveCommandClassId.ManufacturerProprietary, ZWaveCommandClassId.Meter, ZWaveCommandClassId.MeterTblConfig,
        ZWaveCommandClassId.MeterTblMonitor, ZWaveCommandClassId.MeterTblPush, ZWaveCommandClassId.MtpWindowCovering, ZWaveCommandClassId.SensorMultilevel,
        ZWaveCommandClassId.SwitchMultilevel, ZWaveCommandClassId.SwitchToggleMultilevel, ZWaveCommandClassId.Notification, ZWaveCommandClassId.Prepayment,
        ZWaveCommandClassId.PrepaymentEncapsulation, ZWaveCommandClassId.Proprietary, ZWaveCommandClassId.Protection, ZWaveCommandClassId.MeterPulse,
        ZWaveCommandClassId.RateTblConfig, ZWaveCommandClassId.RateTblMonitor, ZWaveCommandClassId.SceneActivation, ZWaveCommandClassId.SceneActuatorConf,
        ZWaveCommandClassId.SceneControllerConf, ZWaveCommandClassId.Schedule, ZWaveCommandClassId.ScheduleEntryLock, ZWaveCommandClassId.ScreenAttributes,
        ZWaveCommandClassId.ScreenMd, ZWaveCommandClassId.SensorConfiguration, ZWaveCommandClassId.SimpleAvControl, ZWaveCommandClassId.SoundSwitch,
        ZWaveCommandClassId.TariffConfig, ZWaveCommandClassId.TariffTblMonitor, ZWaveCommandClassId.ThermostatFanMode, ZWaveCommandClassId.ThermostatFanState,
        ZWaveCommandClassId.ThermostatMode, ZWaveCommandClassId.ThermostatOperatingState, ZWaveCommandClassId.ThermostatSetback, ZWaveCommandClassId.ThermostatSetpoint,
        ZWaveCommandClassId.UserCode, ZWaveCommandClassId.UserCredential, ZWaveCommandClassId.WindowCovering
    ];

    /// <summary>
    /// Returns the endpoints in ascending index order. Version 2 and later reads End Point Report and a Capability Report per
    /// endpoint, both critical; version 1 reads Multi Instance Report per supported application command class of the root.
    /// </summary>
    /// <exception cref="ZWaveTimeoutException">A critical report did not arrive, or the controller did not answer in time.</exception>
    /// <exception cref="ZWaveTransmitException">The node did not acknowledge a Get.</exception>
    /// <exception cref="ZWaveControllerException">The controller rejected a request.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public static Task<List<DiscoveredEndpoint>> DiscoverAsync(ZWaveEndpoint root, CancellationToken cancellationToken) =>
        CommandEncoding.GetInterviewVersion(root, ZWaveCommandClassId.MultiChannel) >= MultiChannelEndPointGet.MinimumVersion
            ? DiscoverEndpointsAsync(root, cancellationToken)
            : DiscoverInstancesAsync(root, cancellationToken);

    // With identical capabilities, only the first endpoint is asked and the others get its capabilities.
    private static async Task<List<DiscoveredEndpoint>> DiscoverEndpointsAsync(ZWaveEndpoint root, CancellationToken cancellationToken)
    {
        var endPoints = await root.GetAsync<MultiChannelEndPointReport>(new MultiChannelEndPointGet(), cancellationToken: cancellationToken).ConfigureAwait(false);
        var discovered = new List<DiscoveredEndpoint>(endPoints.IndividualEndPoints);
        for (var index = (byte)1; index <= endPoints.IndividualEndPoints; index++)
        {
            if (endPoints.Identical && index > 1)
            {
                discovered.Add(discovered[0] with { Index = index });
                continue;
            }

            var endPoint = index;
            var capability = await root.GetAsync<MultiChannelCapabilityReport>(
                new MultiChannelCapabilityGet { EndPoint = endPoint },
                candidate => candidate.EndPoint == endPoint,
                cancellationToken).ConfigureAwait(false);
            discovered.Add(new DiscoveredEndpoint(endPoint, capability.GenericDeviceClass, capability.SpecificDeviceClass, ZWaveCommandClassList.Parse(capability.CommandClassList.Span)));
        }

        return discovered;
    }

    // A missing Multi Instance Report counts as no instance; endpoint n has the command classes with at least n instances.
    private static async Task<List<DiscoveredEndpoint>> DiscoverInstancesAsync(ZWaveEndpoint root, CancellationToken cancellationToken)
    {
        var commandClasses = root.State.Supported.Keys.Where(ApplicationCommandClasses.Contains).Order().ToArray();
        var instances = new List<(ZWaveCommandClassId CommandClass, byte Count)>(commandClasses.Length);
        foreach (var commandClass in commandClasses)
        {
            var report = await root.GetOrNullAsync<MultiChannelMultiInstanceReport>(
                new MultiChannelMultiInstanceGet { CommandClassValue = commandClass },
                candidate => candidate.CommandClassValue == commandClass,
                cancellationToken).ConfigureAwait(false);
            instances.Add((commandClass, report?.Instances ?? 0));
        }

        var count = instances.Count == 0 ? 0 : instances.Max(entry => entry.Count);
        var discovered = new List<DiscoveredEndpoint>(count);
        for (var index = 1; index <= count; index++)
        {
            var supported = instances.Where(entry => entry.Count >= index).Select(entry => entry.CommandClass).ToImmutableArray();
            discovered.Add(new DiscoveredEndpoint((byte)index, 0, 0, new ZWaveCommandClassList(supported, [])));
        }

        return discovered;
    }
}
