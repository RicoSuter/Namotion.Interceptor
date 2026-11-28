using System.Collections.Immutable;

namespace Namotion.ZWave.Network;

/// <summary>
/// An immutable snapshot of a node. <see cref="ActivitySequence"/> counts the frames received from the node, so that a
/// status change decided from a transmission is dropped when the node sent something meanwhile.
/// </summary>
internal sealed record NodeState(
    ZWaveProtocolInfo ProtocolInfo,
    ZWaveNodeStatus Status,
    ImmutableArray<ZWaveEndpoint> Endpoints,
    long ActivitySequence);
