using System.Collections.Immutable;
using Namotion.ZWave;

namespace Namotion.Devices.ZWave.Mapping;

/// <summary>The facts of a node's endpoints, the root (index 0) first.</summary>
internal sealed record ZWaveNodeFacts(ImmutableArray<ZWaveEndpointFacts> Endpoints)
{
    /// <summary>Gets the facts of a node the library knows nothing about yet.</summary>
    public static ZWaveNodeFacts Empty { get; } = new([]);

    /// <summary>Gets whether the node has Multi Channel endpoints.</summary>
    public bool HasEndpoints => Endpoints.Any(endpoint => endpoint.Index > 0);

    /// <summary>Copies the facts of an SDK node.</summary>
    public static ZWaveNodeFacts From(ZWaveNode node) => new([.. node.Endpoints.Select(ZWaveEndpointFacts.From)]);
}
