using System.Collections.Immutable;
using Namotion.ZWave.Network;

namespace Namotion.ZWave;

/// <summary>
/// A node of the network. The object stays the same while the node is in the network, so subscriptions on it stay valid;
/// its properties read immutable snapshots that the controller replaces on its dispatch loop.
/// </summary>
public sealed class ZWaveNode
{
    private volatile NodeState _state;

    internal ZWaveNode(ZWaveNetwork network, byte id, ZWaveProtocolInfo protocolInfo, ZWaveNodeStatus status)
    {
        Network = network;
        Id = id;
        _state = new NodeState(protocolInfo, status, [new ZWaveEndpoint(this, 0)], 0);
    }

    /// <summary>The node ID, 1 to 232.</summary>
    public byte Id { get; }

    public ZWaveProtocolInfo ProtocolInfo => _state.ProtocolInfo;

    public ZWaveNodeStatus Status => _state.Status;

    /// <summary>The root device at index 0, then the Multi Channel endpoints in ascending index order.</summary>
    public ImmutableArray<ZWaveEndpoint> Endpoints => _state.Endpoints;

    internal ZWaveNetwork Network { get; }

    /// <summary>The current snapshot; replaced only on the dispatch loop.</summary>
    internal NodeState State
    {
        get => _state;
        set => _state = value;
    }
}
