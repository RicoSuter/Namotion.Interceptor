using System.Collections.Immutable;
using Namotion.ZWave;

namespace Namotion.Devices.ZWave.Mapping;

/// <summary>The facts of a node's endpoints, the root (index 0) first.</summary>
internal sealed record ZWaveNodeFacts(ImmutableArray<ZWaveEndpointFacts> Endpoints)
{
    /// <summary>Gets the facts of a node the library knows nothing about yet.</summary>
    public static ZWaveNodeFacts Empty { get; } = new([]);

    /// <summary>Gets the root endpoint, or null for empty facts.</summary>
    public ZWaveEndpointFacts? Root => GetEndpoint(0);

    /// <summary>Gets whether the node has Multi Channel endpoints.</summary>
    public bool HasEndpoints => Endpoints.Any(endpoint => endpoint.Index > 0);

    /// <summary>Gets the endpoint with the index, or null.</summary>
    public ZWaveEndpointFacts? GetEndpoint(byte index)
    {
        foreach (var endpoint in Endpoints)
        {
            if (endpoint.Index == index)
            {
                return endpoint;
            }
        }

        return null;
    }

    /// <summary>Copies the facts of an SDK node.</summary>
    public static ZWaveNodeFacts From(ZWaveNode node) => new([.. node.Endpoints.Select(ZWaveEndpointFacts.From)]);
}
