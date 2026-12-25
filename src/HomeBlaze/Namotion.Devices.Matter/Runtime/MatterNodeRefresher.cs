using Microsoft.Extensions.Logging;

namespace Namotion.Devices.Matter.Runtime;

/// <summary>
/// Requests the current attributes of nodes for one connection, with at most one request per node at a time: a refresh
/// requested while one runs runs once more after it. A failed refresh is retried, waiting from 1 second up to 1 minute,
/// until it succeeds, the node is gone or the connection ends, whose next connection brings every node anyway.
/// </summary>
internal sealed class MatterNodeRefresher(MatterController controller, TimeProvider timeProvider, ILogger logger, CancellationToken connectionToken)
{
    private static readonly TimeSpan FirstRetryDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaximumRetryDelay = TimeSpan.FromMinutes(1);

    private readonly Lock _lock = new();

    // The nodes with a refresh running, each with whether another one was requested meanwhile; guarded by _lock.
    private readonly Dictionary<ulong, bool> _running = [];

    /// <summary>Requests a refresh of the node; the node arrives as an update in the event channel.</summary>
    public void Request(ulong nodeId)
    {
        lock (_lock)
        {
            var isRunning = _running.ContainsKey(nodeId);
            _running[nodeId] = isRunning;
            if (isRunning)
            {
                return;
            }
        }

        _ = RunAsync(nodeId);
    }

    private async Task RunAsync(ulong nodeId)
    {
        do
        {
            await RefreshAsync(nodeId).ConfigureAwait(false);
        }
        while (TakeRequest(nodeId));
    }

    /// <summary>Gets whether another refresh was requested while one ran, else ends the node's run.</summary>
    private bool TakeRequest(ulong nodeId)
    {
        lock (_lock)
        {
            if (_running[nodeId] && !connectionToken.IsCancellationRequested)
            {
                _running[nodeId] = false;
                return true;
            }

            _running.Remove(nodeId);
            return false;
        }
    }

    private async Task RefreshAsync(ulong nodeId)
    {
        var delay = FirstRetryDelay;
        while (true)
        {
            try
            {
                await controller.RequestAsync(connection => connection.RefreshNodeAsync(nodeId)).ConfigureAwait(false);
                return;
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Refreshing Matter node {NodeId} failed.", nodeId);

                // InvalidOperationException: the connection ended, and the next one brings every node.
                if (exception is InvalidOperationException || connectionToken.IsCancellationRequested || !controller.Nodes.ContainsKey(nodeId))
                {
                    return;
                }
            }

            try
            {
                await Task.Delay(delay, timeProvider, connectionToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            delay = delay < MaximumRetryDelay / 2 ? delay * 2 : MaximumRetryDelay;
        }
    }
}
