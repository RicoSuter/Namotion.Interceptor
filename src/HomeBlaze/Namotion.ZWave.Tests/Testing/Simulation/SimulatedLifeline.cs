using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Tests.Testing.Simulation;

/// <summary>
/// Association group 1 of a simulated node, shared by Association and Multi Channel Association: node IDs and endpoint
/// destinations, at most <c>maxNodes</c> together. Not thread-safe; the node's lock guards it.
/// </summary>
internal sealed class SimulatedLifeline(byte maxNodes, IEnumerable<byte> nodeIds)
{
    private const byte Marker = 0x00;

    private readonly List<byte> _nodeIds = [.. nodeIds];
    private readonly List<(byte NodeId, byte Endpoint)> _endpoints = [];

    private bool IsFull => _nodeIds.Count + _endpoints.Count >= maxNodes;

    public AssociationReport CreateAssociationReport() =>
        new() { GroupingIdentifier = 1, MaxNodesSupported = maxNodes, ReportsToFollow = 0, NodeId = _nodeIds.ToArray() };

    public MultiChannelAssociationReport CreateMultiChannelAssociationReport()
    {
        List<byte> payload = [1, maxNodes, 0, .. _nodeIds];
        if (_endpoints.Count > 0)
        {
            payload.Add(Marker);
            foreach (var (nodeId, endpoint) in _endpoints)
            {
                payload.Add(nodeId);
                payload.Add(endpoint);
            }
        }

        return new MultiChannelAssociationReport { Payload = payload.ToArray() };
    }

    public void AddNodeIds(ReadOnlySpan<byte> added)
    {
        foreach (var nodeId in added)
        {
            if (!_nodeIds.Contains(nodeId) && !IsFull)
            {
                _nodeIds.Add(nodeId);
            }
        }
    }

    // The node IDs, then after the marker pairs of node ID and endpoint.
    public void AddDestinations(ReadOnlySpan<byte> destinations)
    {
        var markerIndex = destinations.IndexOf(Marker);
        AddNodeIds(markerIndex < 0 ? destinations : destinations[..markerIndex]);
        if (markerIndex < 0)
        {
            return;
        }

        var pairs = destinations[(markerIndex + 1)..];
        for (var index = 0; index + 1 < pairs.Length; index += 2)
        {
            var destination = (pairs[index], pairs[index + 1]);
            if (!_endpoints.Contains(destination) && !IsFull)
            {
                _endpoints.Add(destination);
            }
        }
    }
}
