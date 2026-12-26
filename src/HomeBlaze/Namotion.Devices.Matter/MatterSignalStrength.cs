using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter;

/// <summary>Computes the Thread signal strength of a node from its Thread Network Diagnostics neighbor table.</summary>
internal static class MatterSignalStrength
{
    /// <summary>
    /// Gets the strongest RSSI in dBm among the neighbors that are not children of the node: for a minimal or sleepy end
    /// device the link to its parent, for a router or a full end device the strongest link to a neighbor router. A
    /// neighbor counts with its average RSSI, else its last RSSI; null when no such neighbor reports one.
    /// </summary>
    public static int? FromNeighborTable(IReadOnlyList<ThreadNetworkDiagnostics.NeighborTableStruct>? neighbors)
    {
        if (neighbors is null)
        {
            return null;
        }

        int? strongest = null;
        for (var i = 0; i < neighbors.Count; i++)
        {
            var neighbor = neighbors[i];
            if (neighbor.IsChild)
            {
                continue;
            }

            var rssi = Measured(neighbor.AverageRssi) ?? Measured(neighbor.LastRssi);
            if (rssi is not null && (strongest is null || rssi > strongest))
            {
                strongest = rssi;
            }
        }

        return strongest;
    }

    // An RSSI is never positive; OpenThread reports 127 for a value it has not measured.
    private static sbyte? Measured(sbyte? rssi) => rssi <= 0 ? rssi : null;
}
