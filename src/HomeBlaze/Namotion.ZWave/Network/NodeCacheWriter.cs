using System.Collections.Immutable;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Namotion.ZWave.NodeCache;

namespace Namotion.ZWave.Network;

/// <summary>
/// Saves the node cache of a connection: the newest captured state, one save at a time, once no change came for
/// <see cref="SaveDelay"/>, at once for an immediate request; a captured state that was not written yet when a newer one
/// arrives is dropped. A failed save is logged and never affects the connection, and a save that does not complete in time
/// never hangs the disposal.
/// </summary>
internal sealed class NodeCacheWriter
{
    /// <summary>How long a save waits for further changes, so that a burst of interview results costs one save.</summary>
    public static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(2);

    private readonly ZWaveNetwork _network;
    private readonly IZWaveNodeCache _cache;
    private readonly uint _homeId;
    private readonly WarningLimiter _warnings;
    private readonly Task _writer;

    // Wakes the writer up; one pending signal is enough, as the writer always takes the newest capture.
    private readonly Channel<bool> _signals = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    // Canceled once disposal stops waiting for the saves; disposed by the writer when it ended.
    private readonly CancellationTokenSource _saveCancellation = new();

    private readonly Lock _lock = new();
    private ImmutableArray<NodeCapture> _pending;
    private bool _isImmediate;

    public NodeCacheWriter(ZWaveNetwork network, IZWaveNodeCache cache, uint homeId)
    {
        _network = network;
        _cache = cache;
        _homeId = homeId;
        _warnings = new WarningLimiter(network.Options.TimeProvider, WarningLimiter.OneMinute);
        _writer = Task.Run(WriteAsync, CancellationToken.None);
    }

    /// <summary>
    /// On the dispatch loop: saves the current state of the nodes once the saves before it completed and no further
    /// request came for <see cref="SaveDelay"/>, or without the delay when <paramref name="isImmediate"/> is set.
    /// </summary>
    public void RequestSave(bool isImmediate) => Request(NodeSnapshots.Capture(_network), isImmediate);

    /// <summary>
    /// Once the network stopped: saves the final state of the nodes and completes when it is saved or the save failed, at
    /// the latest after <see cref="ZWaveControllerOptions.NodeCacheSaveTimeout"/>, which cancels the token of the save in
    /// progress and logs a Warning. Never throws.
    /// </summary>
    public async Task CompleteAsync()
    {
        Request(NodeSnapshots.Capture(_network), isImmediate: true);
        _signals.Writer.TryComplete();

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

    private void Request(ImmutableArray<NodeCapture> capture, bool isImmediate)
    {
        lock (_lock)
        {
            _pending = capture;
            _isImmediate |= isImmediate;
        }

        _signals.Writer.TryWrite(true);
    }

    // Never throws.
    private async Task WriteAsync()
    {
        using var saveCancellation = _saveCancellation;
        while (await _signals.Reader.WaitToReadAsync(CancellationToken.None).ConfigureAwait(false))
        {
            _signals.Reader.TryRead(out _);
            await WaitForQuietAsync().ConfigureAwait(false);
            ImmutableArray<NodeCapture> capture;
            lock (_lock)
            {
                capture = _pending;
                _pending = default;
                _isImmediate = false;
            }

            if (!capture.IsDefault)
            {
                await SaveAsync(capture).ConfigureAwait(false);
            }
        }
    }

    // Returns once no request came for SaveDelay, at once after an immediate request, and once disposal completed the signals.
    private async Task WaitForQuietAsync()
    {
        while (!IsImmediate())
        {
            using var stop = new CancellationTokenSource();
            var signaled = _signals.Reader.WaitToReadAsync(stop.Token).AsTask();
            var delay = Task.Delay(SaveDelay, _network.Options.TimeProvider, stop.Token);
            var first = await Task.WhenAny(signaled, delay).ConfigureAwait(false);
            await stop.CancelAsync().ConfigureAwait(false);
            if (first == delay || !await signaled.ConfigureAwait(false))
            {
                return;
            }

            _signals.Reader.TryRead(out _);
        }
    }

    private bool IsImmediate()
    {
        lock (_lock)
        {
            return _isImmediate;
        }
    }

    private async Task SaveAsync(ImmutableArray<NodeCapture> capture)
    {
        var logger = _network.Logger;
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
