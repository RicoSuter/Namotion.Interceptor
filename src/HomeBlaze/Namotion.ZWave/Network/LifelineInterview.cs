using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Network;

/// <summary>
/// The static part of Association and Multi Channel Association on the root: reads association group 1, the lifeline,
/// and, with <see cref="ZWaveControllerOptions.ConfigureLifeline"/>, adds the controller to the lifeline of a Z-Wave Plus
/// node that misses it, as zwave-js does. Never removes a member. Otherwise warns, as the node then sends no unsolicited
/// reports.
/// </summary>
internal static class LifelineInterview
{
    private const byte LifelineGroup = 1;
    private const byte MultiChannelAssociationMarker = 0x00;

    // The version of Multi Channel Association that introduced endpoint destinations of endpoint 0.
    private const byte EndpointAssociationMinimumVersion = 3;

    /// <summary>
    /// Returns the report of group 1 as the capability report of <paramref name="commandClass"/>: of Multi Channel
    /// Association when the root supports it, otherwise of Association; none for Association beside Multi Channel
    /// Association, and none when the report is missing. When the controller was added to the group, the report is the
    /// one read after the Set, or the one before it when the node did not answer.
    /// </summary>
    /// <exception cref="ZWaveTimeoutException">The controller did not answer in time.</exception>
    /// <exception cref="ZWaveTransmitException">The node did not acknowledge a command.</exception>
    /// <exception cref="ZWaveControllerException">The controller rejected a request.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public static async Task<ImmutableArray<IZWaveCommand>> RunAsync(ZWaveNetwork network, ZWaveEndpoint root, ZWaveCommandClassId commandClass, CancellationToken cancellationToken)
    {
        if (commandClass != ZWaveCommandClassId.MultiChannelAssociation && root.Supports(ZWaveCommandClassId.MultiChannelAssociation))
        {
            return [];
        }

        var report = await ReadAsync(root, commandClass, cancellationToken).ConfigureAwait(false);
        if (report is not null && Read(report, network.OwnNodeId) is { HasController: false } lifeline)
        {
            report = await ConfigureAsync(network, root, commandClass, report, lifeline, cancellationToken).ConfigureAwait(false);
        }

        return report is null ? [] : [report];
    }

    /// <summary>
    /// Returns whether the lifeline report among the capability reports of <paramref name="root"/> holds the controller,
    /// see <see cref="ZWaveNode.IsControllerInLifeline"/>.
    /// </summary>
    public static bool? IsControllerInLifeline(EndpointState root, byte ownNodeId) =>
        FindReport(root) is { } report ? Read(report, ownNodeId).HasController : null;

    /// <summary>
    /// Returns the lifeline command class of a restored node whose static part would add the controller to the cached
    /// lifeline, so that it is interviewed again; otherwise null. <paramref name="endpoints"/> are the states of the
    /// node's Multi Channel endpoints, which decide whether the Set needs an endpoint association.
    /// </summary>
    public static ZWaveCommandClassId? FindCommandClassToConfigure(ZWaveNetwork network, ZWaveNode node, EndpointState root, ReadOnlySpan<EndpointState> endpoints)
    {
        if (!network.Options.ConfigureLifeline || !network.IsActive(node) || !root.Supported.ContainsKey(ZWaveCommandClassId.ZWavePlusInfo))
        {
            return null;
        }

        var report = FindReport(root);
        return report is not null
            && Read(report, network.OwnNodeId) is { HasController: false, IsFull: false }
            && CreateSet(root, endpoints, network.OwnNodeId, report.CommandClass) is not null
                ? report.CommandClass
                : null;
    }

    // The report that RunAsync stored: of Multi Channel Association when the root supports it, otherwise of Association.
    private static IZWaveCommand? FindReport(EndpointState root)
    {
        var isMultiChannel = root.Supported.ContainsKey(ZWaveCommandClassId.MultiChannelAssociation);
        foreach (var report in root.CapabilityReports)
        {
            if (isMultiChannel ? report is MultiChannelAssociationReport : report is AssociationReport)
            {
                return report;
            }
        }

        return null;
    }

    private static async Task<IZWaveCommand?> ReadAsync(ZWaveEndpoint root, ZWaveCommandClassId commandClass, CancellationToken cancellationToken) =>
        commandClass == ZWaveCommandClassId.MultiChannelAssociation
            ? await root.GetOrNullAsync<MultiChannelAssociationReport>(
                new MultiChannelAssociationGet { GroupingIdentifier = LifelineGroup },
                candidate => candidate.Payload.Span is [LifelineGroup, ..],
                cancellationToken).ConfigureAwait(false)
            : await root.GetOrNullAsync<AssociationReport>(
                new AssociationGet { GroupingIdentifier = LifelineGroup },
                candidate => candidate.GroupingIdentifier == LifelineGroup,
                cancellationToken).ConfigureAwait(false);

    private static async Task<IZWaveCommand> ConfigureAsync(ZWaveNetwork network, ZWaveEndpoint root, ZWaveCommandClassId commandClass, IZWaveCommand report, Lifeline lifeline, CancellationToken cancellationToken)
    {
        var node = root.Node;
        if (!network.Options.ConfigureLifeline || !network.IsActive(node))
        {
            Warn(network, "The controller is not in the lifeline (association group 1) of node {NodeId}, so the node sends it no unsolicited reports; ConfigureLifeline is off.", node.Id);
            return report;
        }

        // As in zwave-js, only Z-Wave Plus requires group 1 to be the lifeline; on an older node it may control other nodes.
        if (!root.Supports(ZWaveCommandClassId.ZWavePlusInfo))
        {
            Warn(network, "The controller is not in association group 1 of node {NodeId}, which is not Z-Wave Plus, so group 1 is not known to be its lifeline and is not changed; the node may send the controller no unsolicited reports.", node.Id);
            return report;
        }

        if (lifeline.IsFull)
        {
            Warn(network, "The controller is not in the lifeline (association group 1) of node {NodeId}, which is full, so the node sends it no unsolicited reports; no member is removed.", node.Id);
            return report;
        }

        var endpoints = node.Endpoints.Skip(1).Select(endpoint => endpoint.State).ToArray();
        var set = CreateSet(root.State, endpoints, network.OwnNodeId, commandClass);
        if (set is null)
        {
            Warn(network, "The controller is not in the lifeline (association group 1) of node {NodeId}, which needs an endpoint association that its Multi Channel Association version does not support, so the node sends it no unsolicited reports.", node.Id);
            return report;
        }

        network.Logger.TryLog(LogLevel.Information, null, "Adding the controller to the lifeline (association group 1) of node {NodeId} with {Command}.", node.Id, set.GetType().Name);
        await root.SendAsync(set, cancellationToken).ConfigureAwait(false);

        var newReport = await ReadAsync(root, commandClass, cancellationToken).ConfigureAwait(false);
        if (newReport is null || Read(newReport, network.OwnNodeId) is not { HasController: true })
        {
            Warn(network, "The controller is still not in the lifeline (association group 1) of node {NodeId} after it was added, so the node may send it no unsolicited reports.", node.Id);
        }

        return newReport ?? report;
    }

    // The command and destination zwave-js chooses for the root, without its fallbacks after a Set that did not work; null
    // when the node needs an endpoint association that its Multi Channel Association version cannot set.
    private static IZWaveCommand? CreateSet(EndpointState root, ReadOnlySpan<EndpointState> endpoints, byte ownNodeId, ZWaveCommandClassId commandClass)
    {
        if (commandClass == ZWaveCommandClassId.MultiChannelAssociation && NeedsEndpointAssociation(root, endpoints))
        {
            return CommandEncoding.GetInterviewVersion(root, ZWaveCommandClassId.MultiChannelAssociation) >= EndpointAssociationMinimumVersion
                ? new MultiChannelAssociationSet { Payload = new byte[] { LifelineGroup, MultiChannelAssociationMarker, ownNodeId, 0 } }
                : null;
        }

        return root.Supported.ContainsKey(ZWaveCommandClassId.Association)
            ? new AssociationSet { GroupingIdentifier = LifelineGroup, NodeId = new[] { ownNodeId } }
            : new MultiChannelAssociationSet { Payload = new byte[] { LifelineGroup, ownNodeId } };
    }

    // A Multi Channel node whose endpoints have no association of their own reports for them through the root's lifeline,
    // which then needs the controller as endpoint 0 so that the reports keep their source endpoint.
    private static bool NeedsEndpointAssociation(EndpointState root, ReadOnlySpan<EndpointState> endpoints)
    {
        if (!root.Supported.ContainsKey(ZWaveCommandClassId.MultiChannel) || endpoints.IsEmpty)
        {
            return false;
        }

        foreach (var endpoint in endpoints)
        {
            if (endpoint.Supported.ContainsKey(ZWaveCommandClassId.Association) || endpoint.Supported.ContainsKey(ZWaveCommandClassId.MultiChannelAssociation))
            {
                return false;
            }
        }

        return true;
    }

    private static void Warn(ZWaveNetwork network, string message, byte nodeId) =>
        network.Logger.TryLog(LogLevel.Warning, null, message, nodeId);

    private static Lifeline Read(IZWaveCommand report, byte ownNodeId) => report switch
    {
        AssociationReport association => Read(association, ownNodeId),
        MultiChannelAssociationReport multiChannelAssociation => Read(multiChannelAssociation, ownNodeId),
        _ => default
    };

    private static Lifeline Read(AssociationReport report, byte ownNodeId)
    {
        var nodeIds = report.NodeId.Span;
        var isFull = nodeIds.Length >= report.MaxNodesSupported;
        if (nodeIds.Contains(ownNodeId))
        {
            return new Lifeline(true, isFull);
        }

        return new Lifeline(report.ReportsToFollow == 0 ? false : null, isFull);
    }

    // The node IDs, then after the marker pairs of node ID and endpoint; endpoint 0 of the controller counts as well.
    private static Lifeline Read(MultiChannelAssociationReport report, byte ownNodeId)
    {
        var payload = report.Payload.Span;
        if (payload.Length < 3)
        {
            return default;
        }

        var destinations = payload[3..];
        var marker = destinations.IndexOf(MultiChannelAssociationMarker);
        var nodeIds = marker < 0 ? destinations : destinations[..marker];
        var endpoints = marker < 0 ? [] : destinations[(marker + 1)..];
        var isFull = nodeIds.Length + endpoints.Length / 2 >= payload[1];
        if (nodeIds.Contains(ownNodeId))
        {
            return new Lifeline(true, isFull);
        }

        for (var index = 0; index + 1 < endpoints.Length; index += 2)
        {
            if (endpoints[index] == ownNodeId && endpoints[index + 1] == 0)
            {
                return new Lifeline(true, isFull);
            }
        }

        return new Lifeline(payload[2] == 0 ? false : null, isFull);
    }

    // HasController is null when the group continues in reports that were not read, or the report is malformed.
    private readonly record struct Lifeline(bool? HasController, bool IsFull);
}
