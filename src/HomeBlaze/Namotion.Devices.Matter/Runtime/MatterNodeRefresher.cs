using Microsoft.Extensions.Logging;
using Namotion.Matter;

namespace Namotion.Devices.Matter.Runtime;

/// <summary>
/// Requests the current attributes of nodes for one connection, with at most one request per node at a time: a request
/// while one runs adds one more refresh after the running one. A failed refresh whose error can pass, a server error or a
/// timeout, is retried, waiting from 1 second up to 1 minute, until it succeeds, the node is gone, or the connection ends
/// (<see cref="Dispose"/>), whose next connection brings every node anyway.
/// </summary>
internal sealed class MatterNodeRefresher : IDisposable
{
    private static readonly TimeSpan FirstRetryDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaximumRetryDelay = TimeSpan.FromMinutes(1);

    private readonly MatterController _controller;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;
    private readonly Lock _lock = new();

    // Canceled and disposed by Dispose. The token is taken first, as a retry wait can still use it after the disposal,
    // which a canceled token allows but the Token property does not.
    private readonly CancellationTokenSource _stopping = new();
    private readonly CancellationToken _stoppingToken;

    // The nodes with a refresh running, each with whether another one was requested meanwhile; guarded by _lock.
    private readonly Dictionary<ulong, bool> _running = [];

    public MatterNodeRefresher(MatterController controller, TimeProvider timeProvider, ILogger logger)
    {
        _controller = controller;
        _timeProvider = timeProvider;
        _logger = logger;
        _stoppingToken = _stopping.Token;
    }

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

    /// <summary>
    /// Gets whether a refresh of the node runs or waits to retry. Once it ended, the refreshed node can still wait in the
    /// event channel, so this says nothing about whether the node is applied.
    /// </summary>
    public bool IsRunning(ulong nodeId)
    {
        lock (_lock)
        {
            return _running.ContainsKey(nodeId);
        }
    }

    /// <summary>Gets whether <see cref="Dispose"/> stopped the retries, for tests.</summary>
    internal bool IsStopped => _stoppingToken.IsCancellationRequested;

    /// <summary>Stops the retries once the connection ended.</summary>
    public void Dispose()
    {
        _stopping.Cancel();
        _stopping.Dispose();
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
            if (_running[nodeId] && !_stoppingToken.IsCancellationRequested)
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
        while (!_stoppingToken.IsCancellationRequested && _controller.Nodes.ContainsKey(nodeId))
        {
            try
            {
                // Not canceled by stopping: the end of the connection fails the request with a message that says so.
                await _controller.RequestAsync(connection => connection.RefreshNodeAsync(nodeId, CancellationToken.None)).ConfigureAwait(false);
                return;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Refreshing Matter node {NodeId} failed.", nodeId);
                if (!CanPass(exception))
                {
                    return;
                }
            }

            try
            {
                await Task.Delay(delay, _timeProvider, _stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            delay = delay < MaximumRetryDelay / 2 ? delay * 2 : MaximumRetryDelay;
        }
    }

    /// <summary>
    /// Gets whether a refresh can succeed when it is retried: after a timeout or an error the server answered, but not for
    /// an unknown node or a request the server rejects, an answer that could not be read, or an ended connection
    /// (<see cref="InvalidOperationException"/>).
    /// </summary>
    private static bool CanPass(Exception exception) => exception switch
    {
        TimeoutException => true,
        MatterException { InnerException: null } matterException => matterException.ErrorCode is not
            (MatterErrorCode.NodeNotExists or MatterErrorCode.InvalidArguments or MatterErrorCode.InvalidCommand or MatterErrorCode.VersionMismatch),
        _ => false
    };
}
