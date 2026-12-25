using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Network;

/// <summary>
/// Runs received frames and work items one at a time on one loop. A work item runs after every frame that could be read
/// from the frames when it was queued, and after the work items queued before it, also when the loop did not read those
/// frames yet. The loop stops once the frames completed and their source's completion settled.
/// </summary>
internal sealed class DispatchLoop : IDisposable
{
    private readonly ChannelReader<DataFrame> _frames;
    private readonly Task _framesSourceCompletion;
    private readonly Action<DataFrame> _handleFrame;
    private readonly Func<Exception> _createStoppedException;
    private readonly ILogger _logger;
    private readonly Channel<DispatchItem> _items = Channel.CreateUnbounded<DispatchItem>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _stopping = new();

    // Held while frames move from _frames to _items, so that no frame is between the two when a work item is written.
    private readonly Lock _forwarding = new();

    /// <param name="frames">
    /// The received frames, in their order. Read from the loop and from <see cref="InvokeAsync"/> at the same time, so the
    /// channel must allow several readers.
    /// </param>
    /// <param name="framesSourceCompletion">
    /// Completes, or faults, once the source of <paramref name="frames"/> settled why it stopped; awaited before
    /// <see cref="InvokeAsync"/> starts to reject work items.
    /// </param>
    /// <param name="handleFrame">Handles one frame on the loop. An exception is logged at Warning.</param>
    /// <param name="createStoppedException">Creates the exception of a work item queued after the loop stopped.</param>
    /// <param name="logger">The logger.</param>
    public DispatchLoop(ChannelReader<DataFrame> frames, Task framesSourceCompletion, Action<DataFrame> handleFrame, Func<Exception> createStoppedException, ILogger logger)
    {
        _frames = frames;
        _framesSourceCompletion = framesSourceCompletion;
        _handleFrame = handleFrame;
        _createStoppedException = createStoppedException;
        _logger = logger;
        Stopping = _stopping.Token;
        var forwarder = Task.Run(ForwardFramesAsync, CancellationToken.None);
        var loop = Task.Run(RunAsync, CancellationToken.None);
        Completion = Task.WhenAll(forwarder, loop);
    }

    /// <summary>Canceled once the loop rejects work items. Still valid after disposal.</summary>
    public CancellationToken Stopping { get; }

    /// <summary>Completes once the frames completed and the loop ran every frame and work item queued before.</summary>
    public Task Completion { get; }

    /// <summary>
    /// Runs a work item on the loop. The task completes when the work item ran, and faults with its exception when it threw.
    /// Never await it from the loop.
    /// </summary>
    public Task InvokeAsync(Action work)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool isQueued;
        lock (_forwarding)
        {
            // The forwarder may lag behind the frames, such as a report that preceded the transmit report whose result
            // queues this work item, and the work item must see that report.
            ForwardReadableFrames();
            isQueued = _items.Writer.TryWrite(new DispatchItem(default, work, completion));
        }

        if (!isQueued)
        {
            completion.TrySetException(_createStoppedException());
        }

        return completion.Task;
    }

    /// <summary>
    /// Queues a work item on the loop like <see cref="InvokeAsync"/>, without a task to await. Returns false, and runs
    /// nothing, when the loop stopped. An exception of the work item is logged at Warning.
    /// </summary>
    public bool TryPost(Action work)
    {
        lock (_forwarding)
        {
            ForwardReadableFrames();
            return _items.Writer.TryWrite(new DispatchItem(default, work, null));
        }
    }

    private async Task ForwardFramesAsync()
    {
        while (await _frames.WaitToReadAsync(CancellationToken.None).ConfigureAwait(false))
        {
            lock (_forwarding)
            {
                ForwardReadableFrames();
            }
        }

        await _framesSourceCompletion.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _items.Writer.TryComplete();
        await _stopping.CancelAsync().ConfigureAwait(false);
    }

    private void ForwardReadableFrames()
    {
        while (_frames.TryRead(out var frame))
        {
            _items.Writer.TryWrite(new DispatchItem(frame, null, null));
        }
    }

    private async Task RunAsync()
    {
        await foreach (var item in _items.Reader.ReadAllAsync(CancellationToken.None).ConfigureAwait(false))
        {
            if (item.Work is { } work)
            {
                RunWork(work, item.Completion);
            }
            else
            {
                HandleFrame(item.Frame);
            }
        }
    }

    private void HandleFrame(DataFrame frame)
    {
        try
        {
            _handleFrame(frame);
        }
        catch (Exception exception)
        {
            _logger.TryLog(LogLevel.Warning, exception, "Handling function 0x{Function:X2} failed.", frame.Function);
        }
    }

    private void RunWork(Action work, TaskCompletionSource? completion)
    {
        try
        {
            work();
            completion?.TrySetResult();
        }
        catch (Exception exception) when (completion is not null)
        {
            completion.TrySetException(exception);
        }
        catch (Exception exception)
        {
            _logger.TryLog(LogLevel.Warning, exception, "A work item of the dispatch loop failed.");
        }
    }

    /// <summary>Disposes the stopping token's source; call once <see cref="Completion"/> completed and nothing uses it.</summary>
    public void Dispose() => _stopping.Dispose();
}
