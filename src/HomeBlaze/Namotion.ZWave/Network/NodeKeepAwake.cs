namespace Namotion.ZWave.Network;

/// <summary>
/// Keeps a node awake until disposed: while any is held, an awake node is not sent back to sleep. Once the last one is
/// released, an idle queue sends the node to sleep after <see cref="ZWaveControllerOptions.SendToSleepDelay"/>.
/// </summary>
internal sealed class NodeKeepAwake : IAsyncDisposable
{
    private readonly ZWaveNetwork _network;
    private readonly ZWaveNode _node;
    private int _isDisposed;

    private NodeKeepAwake(ZWaveNetwork network, ZWaveNode node)
    {
        _network = network;
        _node = node;
    }

    /// <summary>
    /// Raises the node's <see cref="NodeState.KeepAwakeCount"/> on the dispatch loop; the work item is queued before this
    /// method first yields.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    public static async Task<NodeKeepAwake> AcquireAsync(ZWaveNetwork network, ZWaveNode node)
    {
        NodeKeepAwake? keepAwake = null;
        await network.InvokeAsync(() => keepAwake = Acquire(network, node)).ConfigureAwait(false);
        return keepAwake!;
    }

    /// <summary>On the dispatch loop: raises the node's <see cref="NodeState.KeepAwakeCount"/> at once.</summary>
    public static NodeKeepAwake Acquire(ZWaveNetwork network, ZWaveNode node)
    {
        node.State = node.State with { KeepAwakeCount = node.State.KeepAwakeCount + 1 };
        return new NodeKeepAwake(network, node);
    }

    /// <summary>Releases the node once; does nothing when the network stopped.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _isDisposed, 1) != 0)
        {
            return;
        }

        try
        {
            await _network.InvokeAsync(Release).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is ObjectDisposedException or ZWaveConnectionException)
        {
            // The network stopped, so no node is sent to sleep any more.
        }
    }

    // On the dispatch loop.
    private void Release()
    {
        var count = _node.State.KeepAwakeCount - 1;
        _node.State = _node.State with { KeepAwakeCount = count };
        if (count == 0)
        {
            _node.SendQueue.OnKeepAwakeReleased();
        }
    }
}
