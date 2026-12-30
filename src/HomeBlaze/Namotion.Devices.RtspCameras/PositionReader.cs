using Microsoft.Extensions.Logging;
using Namotion.Devices.RtspCameras.Onvif;

namespace Namotion.Devices.RtspCameras;

/// <summary>Reads where a camera looks, for one configuration.</summary>
/// <param name="readAsync">Asks the camera. Its token is canceled when a command must not wait for the answer.</param>
/// <param name="timeProvider">The clock.</param>
/// <param name="logger">Gets each new problem once.</param>
/// <param name="onChanged">Called after each reading, without values when it failed. Can also be called right after <paramref name="stopping"/> is canceled.</param>
/// <param name="stopping">Ends the reading.</param>
internal sealed class PositionReader(
    Func<CancellationToken, Task<OnvifPosition>> readAsync, TimeProvider timeProvider, ILogger logger,
    Action<OnvifPosition> onChanged, CancellationToken stopping)
{
    // A held button moves the camera again at most a second after the answer to the last move, so nothing is read until it is
    // released.
    private static readonly TimeSpan FirstDelay = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaximumTime = TimeSpan.FromSeconds(30);

    private readonly Lock _lock = new();
    private CancellationTokenSource? _reading; // Null while nothing is read or going to be read
    private string? _loggedProblem;

    /// <summary>Reads the position once, unless it is going to be read anyway.</summary>
    public void ReadOnce()
    {
        lock (_lock)
        {
            if (_reading is null)
            {
                Start(ReadAsync);
            }
        }
    }

    /// <summary>
    /// Has to be called for every command that tells the camera to move or stop. Ends a reading that is running, so that the
    /// command does not wait for it. A moment after the command has ended, also with a failure, it reads the position until it
    /// stays the same, for at most 30 seconds.
    /// </summary>
    public void ReadUntilUnchanged(Task command)
    {
        CancellationTokenSource? replaced;
        lock (_lock)
        {
            replaced = _reading;
            Start(cancellationToken => ReadUntilUnchangedAsync(command, cancellationToken));
        }

        replaced?.Cancel();
    }

    // Called inside the lock.
    private void Start(Func<CancellationToken, Task> runAsync)
    {
        var reading = _reading = new CancellationTokenSource();

        // Without the context of the caller, such as its transaction.
        ThreadPool.UnsafeQueueUserWorkItem(static run => _ = run.Reader.RunAsync(run.runAsync, run.reading), (Reader: this, runAsync, reading), preferLocal: false);
    }

    private async Task RunAsync(Func<CancellationToken, Task> runAsync, CancellationTokenSource reading)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(stopping, reading.Token);
        try
        {
            await runAsync(cancellation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Replaced or stopped.
        }

        lock (_lock)
        {
            if (_reading == reading)
            {
                _reading = null;
            }
        }
    }

    private async Task ReadUntilUnchangedAsync(Task command, CancellationToken cancellationToken)
    {
        await command.WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        var startedAt = timeProvider.GetTimestamp();
        await Task.Delay(FirstDelay, timeProvider, cancellationToken).ConfigureAwait(false);
        var position = await ReadAsync(cancellationToken).ConfigureAwait(false);
        OnvifPosition? previous = null;
        while ((position is null || position != previous) && timeProvider.GetElapsedTime(startedAt) + Interval <= MaximumTime)
        {
            await Task.Delay(Interval, timeProvider, cancellationToken).ConfigureAwait(false);
            previous = position;
            position = await ReadAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Returns null when the reading failed.</summary>
    private async Task<OnvifPosition?> ReadAsync(CancellationToken cancellationToken)
    {
        stopping.ThrowIfCancellationRequested(); // Reaches the other token only after a moment
        OnvifPosition? position = null;
        try
        {
            position = await readAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            stopping.ThrowIfCancellationRequested();
            cancellationToken.ThrowIfCancellationRequested();
            if (exception.Message != _loggedProblem)
            {
                _loggedProblem = exception.Message;
                logger.LogWarning(exception, "The position of the camera is not known. {Message}", exception.Message);
            }
        }

        Report(position ?? new OnvifPosition());
        return position;
    }

    private void Report(OnvifPosition position)
    {
        try
        {
            onChanged(position);
        }
        catch (Exception exception)
        {
            // Somebody who is told about the state failed, which must not end the reading.
            logger.LogError(exception, "The state of the camera could not be updated.");
        }
    }
}
