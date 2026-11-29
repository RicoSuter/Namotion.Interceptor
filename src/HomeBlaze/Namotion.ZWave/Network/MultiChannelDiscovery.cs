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
    /// <summary>
    /// Returns the endpoints in ascending index order. Version 2 and later reads End Point Report and a Capability Report per
    /// endpoint, both critical; version 1 reads Multi Instance Report per supported command class of the root.
    /// </summary>
    /// <exception cref="ZWaveTimeoutException">A critical report did not arrive, or the controller did not answer in time.</exception>
    /// <exception cref="ZWaveTransmitException">The node did not acknowledge a Get.</exception>
    /// <exception cref="ZWaveControllerException">The controller rejected a request.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public static Task<List<DiscoveredEndpoint>> DiscoverAsync(ZWaveEndpoint root, CancellationToken cancellationToken) =>
        CommandEncoding.GetVersion(root, ZWaveCommandClassId.MultiChannel) >= MultiChannelEndPointGet.MinimumVersion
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
        var commandClasses = root.State.Supported.Keys.Where(id => id != ZWaveCommandClassId.MultiChannel).Order().ToArray();
        var instances = new List<(ZWaveCommandClassId CommandClass, byte Count)>(commandClasses.Length);
        foreach (var commandClass in commandClasses)
        {
            var report = await root.Node.SendQueue.GetAsync<MultiChannelMultiInstanceReport>(
                root,
                new MultiChannelMultiInstanceGet { CommandClassValue = commandClass },
                candidate => candidate.CommandClassValue == commandClass,
                returnsNullOnTimeout: true,
                cancellationToken).ConfigureAwait(false) as MultiChannelMultiInstanceReport;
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
