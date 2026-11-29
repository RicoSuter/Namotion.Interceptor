using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Network;

/// <summary>
/// The static part of Association and Multi Channel Association on the root: reads association group 1, the lifeline,
/// once and warns when the controller is not in it, as the node then sends no unsolicited reports. Sends no Set: the
/// interview does not configure lifelines.
/// </summary>
internal static class LifelineInterview
{
    private const byte LifelineGroup = 1;
    private const byte MultiChannelAssociationMarker = 0x00;

    /// <summary>
    /// Returns the report of group 1 as the capability report of <paramref name="commandClass"/>: of Multi Channel
    /// Association when the root supports it, otherwise of Association; none for Association beside Multi Channel
    /// Association, and none when the report is missing.
    /// </summary>
    /// <exception cref="ZWaveTimeoutException">The controller did not answer in time.</exception>
    /// <exception cref="ZWaveTransmitException">The node did not acknowledge the Get.</exception>
    /// <exception cref="ZWaveControllerException">The controller rejected a request.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public static async Task<ImmutableArray<IZWaveCommand>> RunAsync(ZWaveNetwork network, ZWaveEndpoint root, ZWaveCommandClassId commandClass, CancellationToken cancellationToken)
    {
        bool? hasController;
        IZWaveCommand? report;
        if (commandClass == ZWaveCommandClassId.MultiChannelAssociation)
        {
            var multiChannelReport = await root.GetOrNullAsync<MultiChannelAssociationReport>(
                new MultiChannelAssociationGet { GroupingIdentifier = LifelineGroup },
                candidate => candidate.Payload.Span is [LifelineGroup, ..],
                cancellationToken).ConfigureAwait(false);
            report = multiChannelReport;
            hasController = multiChannelReport is null ? null : HasController(multiChannelReport, network.OwnNodeId);
        }
        else if (!root.Supports(ZWaveCommandClassId.MultiChannelAssociation))
        {
            var associationReport = await root.GetOrNullAsync<AssociationReport>(
                new AssociationGet { GroupingIdentifier = LifelineGroup },
                candidate => candidate.GroupingIdentifier == LifelineGroup,
                cancellationToken).ConfigureAwait(false);
            report = associationReport;
            hasController = associationReport is null ? null : HasController(associationReport, network.OwnNodeId);
        }
        else
        {
            return [];
        }

        if (hasController == false)
        {
            network.Logger.TryLog(
                LogLevel.Warning,
                null,
                "The controller is not in the lifeline (association group 1) of node {NodeId}, so the node sends it no unsolicited reports; the interview does not change associations.",
                root.Node.Id);
        }

        return report is null ? [] : [report];
    }

    // Null when the group continues in reports that were not read.
    private static bool? HasController(AssociationReport report, byte ownNodeId)
    {
        if (report.NodeId.Span.Contains(ownNodeId))
        {
            return true;
        }

        return report.ReportsToFollow == 0 ? false : null;
    }

    // The node IDs, then after the marker pairs of node ID and endpoint; endpoint 0 of the controller counts as well.
    private static bool? HasController(MultiChannelAssociationReport report, byte ownNodeId)
    {
        var payload = report.Payload.Span;
        if (payload.Length < 3)
        {
            return null;
        }

        var destinations = payload[3..];
        var marker = destinations.IndexOf(MultiChannelAssociationMarker);
        var nodeIds = marker < 0 ? destinations : destinations[..marker];
        if (nodeIds.Contains(ownNodeId))
        {
            return true;
        }

        if (marker >= 0)
        {
            var endpoints = destinations[(marker + 1)..];
            for (var index = 0; index + 1 < endpoints.Length; index += 2)
            {
                if (endpoints[index] == ownNodeId && endpoints[index + 1] == 0)
                {
                    return true;
                }
            }
        }

        return payload[2] == 0 ? false : null;
    }
}
