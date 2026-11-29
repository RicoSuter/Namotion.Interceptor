using System.Collections.Immutable;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Namotion.ZWave.NodeCache;

namespace Namotion.ZWave.Network;

/// <summary>
/// Saves the node cache of a connection: the newest captured state, one save at a time; a captured state that was not
/// written yet when a newer one arrives is dropped. A failed save is logged and never affects the connection, and a save
/// that does not complete in time never hangs the disposal.
/// </summary>
internal sealed class NodeCacheWriter
{
    private readonly ZWaveNetwork _network;
    private readonly IZWaveNodeCache _cache;
    private readonly uint _homeId;
    private readonly WarningLimiter _warnings;
    private readonly Channel<ImmutableArray<NodeCapture>> _captures = Channel.CreateBounded<ImmutableArray<NodeCapture>>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
    private readonly Task _writer;

    // Canceled once disposal stops waiting for the saves; disposed by the writer when it ended.
    private readonly CancellationTokenSource _saveCancellation = new();

    public NodeCacheWriter(ZWaveNetwork network, IZWaveNodeCache cache, uint homeId)
    {
        _network = network;
        _cache = cache;
        _homeId = homeId;
        _warnings = new WarningLimiter(network.Options.TimeProvider, WarningLimiter.OneMinute);
        _writer = Task.Run(WriteAsync, CancellationToken.None);
    }

    /// <summary>On the dispatch loop: saves the current state of the nodes once the saves before it completed.</summary>
    public void RequestSave() => _captures.Writer.TryWrite(NodeSnapshots.Capture(_network));

    /// <summary>
    /// Once the network stopped: saves the final state of the nodes and completes when it is saved or the save failed, at
    /// the latest after <see cref="ZWaveControllerOptions.NodeCacheSaveTimeout"/>, which cancels the token of the save in
    /// progress and logs a Warning. Never throws.
    /// </summary>
    public async Task CompleteAsync()
    {
        if (_captures.Writer.TryWrite(NodeSnapshots.Capture(_network)))
        {
            _captures.Writer.TryComplete();
        }

        var timeout = _network.Options.NodeCacheSaveTimeout;
        try
        {
            await _writer.WaitAsync(timeout, _network.Options.TimeProvider, CancellationToken.None).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            try
            {
                await _saveCancellation.CancelAsync().ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
                // The writer ended right after the timeout.
            }

            _network.Logger.TryLog(LogLevel.Warning, null, "Saving the Z-Wave node cache did not complete within {Timeout} s; it was canceled and the last state may not be saved.", timeout.TotalSeconds);
        }
    }

    // Never throws.
    private async Task WriteAsync()
    {
        var logger = _network.Logger;
        using var saveCancellation = _saveCancellation;
        await foreach (var capture in _captures.Reader.ReadAllAsync(CancellationToken.None).ConfigureAwait(false))
        {
            try
            {
                await _cache.SaveAsync(_homeId, NodeSnapshots.Create(capture, logger), _saveCancellation.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException exception) when (_saveCancellation.IsCancellationRequested)
            {
                // Disposal already logged that it stopped waiting.
                logger.TryLog(LogLevel.Debug, exception, "Saving the Z-Wave node cache was canceled.");
            }
            catch (Exception exception)
            {
                // The details go to Debug only, as the message of a file cache may name the file, which holds the home ID.
                if (_warnings.TryTake())
                {
                    logger.TryLog(LogLevel.Warning, null, "Saving the Z-Wave node cache failed with {ExceptionType}; the details are logged at Debug.", exception.GetType().Name);
                }

                logger.TryLog(LogLevel.Debug, exception, "Saving the Z-Wave node cache failed.");
            }
        }
    }
}
