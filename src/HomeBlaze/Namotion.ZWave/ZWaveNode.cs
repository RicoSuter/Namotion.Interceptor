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
        SendQueue = new NodeSendQueue(network, this);
    }

    /// <summary>The node ID, 1 to 232.</summary>
    public byte Id { get; }

    public ZWaveProtocolInfo ProtocolInfo => _state.ProtocolInfo;

    public ZWaveNodeStatus Status => _state.Status;

    /// <summary>The root device at index 0, then the Multi Channel endpoints in ascending index order.</summary>
    public ImmutableArray<ZWaveEndpoint> Endpoints => _state.Endpoints;

    /// <summary>
    /// Sends No Operation once, in the node's queue but also while the node is asleep, and returns whether the node
    /// acknowledged it. A node that does not becomes <see cref="ZWaveNodeStatus.Dead"/>, or
    /// <see cref="ZWaveNodeStatus.Asleep"/> when it can sleep, unless it sent a frame meanwhile.
    /// </summary>
    /// <exception cref="ZWaveTimeoutException">The controller did not acknowledge, answer or report the transmission in time.</exception>
    /// <exception cref="ZWaveControllerException">The controller rejected the request.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="ObjectDisposedException">The controller was disposed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public Task<bool> PingAsync(CancellationToken cancellationToken = default) => SendQueue.PingAsync(cancellationToken);

    internal ZWaveNetwork Network { get; }

    /// <summary>The node's requests, written one at a time in their order.</summary>
    internal NodeSendQueue SendQueue { get; }

    /// <summary>The current snapshot; replaced only on the dispatch loop.</summary>
    internal NodeState State
    {
        get => _state;
        set => _state = value;
    }
}
