using HomeBlaze.Cameras.Abstractions.Video;
using Namotion.Devices.RtspCameras.H264;
using Namotion.Devices.RtspCameras.Rtsp;

namespace Namotion.Devices.RtspCameras.Streaming;

/// <summary>
/// Live video of one stream address: at most one connection, shared by all viewers. The first viewer opens it, and it closes
/// 10 seconds after the last one left. A lost connection is opened again as long as somebody watches.
/// </summary>
/// <remarks>
/// A single loop, <see cref="RunAsync"/>, opens, reads and closes the connection. It starts with the first viewer and ends
/// when there is none, so two connections never overlap. What it shares with the viewers is guarded by one lock, which is
/// also the lock of their queues. No code from outside runs inside the lock: it is never held during an await, and what it
/// wakes there continues on another thread. <paramref name="onChanged"/> is called by the loop, outside the lock and one
/// call after the other: with true when a connection delivers its first picture, and with false when it has ended or could
/// not be opened, then with the failure if there is one. After two connections in a row that failed soon after their first
/// picture, the next one is reported as open together with the failure, and again without it once it has played for 15
/// seconds or nobody watches anymore. A connection that ends because of <paramref name="stopping"/> may be reported or not.
/// </remarks>
/// <param name="options">The camera, for the messages.</param>
/// <param name="open">Opens a connection.</param>
/// <param name="timeProvider">The clock.</param>
/// <param name="onChanged">See the remarks. Must not throw.</param>
/// <param name="stopping">Ends the video for good, with all viewers.</param>
internal sealed class SharedStream(
    RtspConnectionOptions options,
    Func<CancellationToken, Task<IH264Source>> open,
    TimeProvider timeProvider,
    Action<bool, CameraException?> onChanged,
    CancellationToken stopping)
{
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ProvenAfter = TimeSpan.FromSeconds(15);
    private static readonly int[] RetrySeconds = [1, 2, 4, 8, 15];

    // Only used by the loop
    private readonly StreamClock _clock = new(timeProvider);
    private int _unprovenCount; // Connections with pictures since one has played for long enough

    private readonly Lock _lock = new();
    private readonly List<SharedStreamViewer> _viewers = [];
    private bool _isRunning; // Whether there is a loop
    private VideoFormat? _format; // Null while no connection delivers pictures
    private long _idleSince; // When the last viewer left
    private TaskCompletionSource<(H264Format Format, H264Frame Frame)?>? _nextKeyFrame;
    private CameraException? _failure; // Of the last attempt, until a connection is reported without it
    private long _failedAt;
    private TimeSpan _retryDelay;
    private int _failureCount; // Since a connection has played for long enough

    /// <summary>
    /// Adds a viewer and returns when the video runs. Throws <see cref="CameraException"/> when it cannot be opened, and also
    /// before the next attempt after a failure is due, so that many viewers cause no more attempts than one.
    /// </summary>
    public async Task<IVideoStream> OpenAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var viewer = new SharedStreamViewer(_lock, Leave);
        lock (_lock)
        {
            if (stopping.IsCancellationRequested)
            {
                throw CreateStoppedException();
            }

            if (_format is null && _failure is not null && timeProvider.GetElapsedTime(_failedAt) < _retryDelay)
            {
                throw new CameraException(_failure.Message, _failure);
            }

            _viewers.Add(viewer);
            if (_format is not null)
            {
                viewer.TryOpen(_format);
            }

            if (!_isRunning)
            {
                // Without the context of the caller, such as its transaction, because the loop works for all viewers.
                _isRunning = true;
                ThreadPool.UnsafeQueueUserWorkItem(static stream => _ = stream.RunAsync(), this, preferLocal: false);
            }
        }

        try
        {
            var failure = await viewer.Opening.WaitAsync(cancellationToken).ConfigureAwait(false);
            return failure is null ? viewer : throw new CameraException(failure.Message, failure);
        }
        catch (OperationCanceledException)
        {
            Leave(viewer);
            throw;
        }
    }

    /// <summary>
    /// The next key frame of the open connection, or null when there is none or it ends before. Waiting for it does not keep
    /// the connection open.
    /// </summary>
    public Task<(H264Format Format, H264Frame Frame)?> GetNextKeyFrameAsync()
    {
        lock (_lock)
        {
            if (_format is null)
            {
                return Task.FromResult<(H264Format, H264Frame)?>(null);
            }

            _nextKeyFrame ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
            return _nextKeyFrame.Task;
        }
    }

    private void Leave(SharedStreamViewer viewer)
    {
        lock (_lock)
        {
            viewer.Drop();
            viewer.End();
            RemoveViewers(other => other == viewer);
        }
    }

    // Called inside the lock.
    private void RemoveViewers(Predicate<SharedStreamViewer> predicate)
    {
        if (_viewers.RemoveAll(predicate) > 0 && _viewers.Count == 0)
        {
            _idleSince = timeProvider.GetTimestamp();
        }
    }

    private async Task RunAsync()
    {
        try
        {
            while (HasViewers())
            {
                var failure = await PlayAsync().ConfigureAwait(false);
                onChanged(false, failure);
                if (failure is not null)
                {
                    await Task.Delay(Fail(failure), timeProvider, stopping).ConfigureAwait(false);
                }
            }
        }
        catch
        {
            // Mostly the cancellation. Without a loop, nobody else would end the viewers.
            EndViewers();
            throw;
        }
    }

    /// <summary>Returns whether the loop goes on. It must end when this returns false.</summary>
    private bool HasViewers()
    {
        lock (_lock)
        {
            _isRunning = _viewers.Count > 0;
            return _isRunning;
        }
    }

    /// <summary>Plays one connection until nobody watches anymore, or returns why it has ended.</summary>
    private async Task<CameraException?> PlayAsync()
    {
        using var timeout = new CancellationTokenSource(RtspConnectionOptions.PictureTimeout, timeProvider);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(stopping, timeout.Token);
        try
        {
            var source = await open(cancellation.Token).ConfigureAwait(false);
            await using (source.ConfigureAwait(false))
            {
                try
                {
                    await PassOnAsync(source, timeout, cancellation.Token).ConfigureAwait(false);
                }
                finally
                {
                    // Before the connection is closed, because that can take a second.
                    EndConnection();
                }
            }

            return null;
        }
        catch (CameraException exception)
        {
            return exception;
        }
        catch (Exception exception) when (!stopping.IsCancellationRequested)
        {
            return exception is OperationCanceledException
                ? options.CreatePictureTimeoutException(exception)
                : options.CreateException("cannot be played.", exception);
        }
    }

    private async Task PassOnAsync(IH264Source source, CancellationTokenSource timeout, CancellationToken cancellationToken)
    {
        _clock.Restart();
        long? startedAt = null;
        await foreach (var frame in source.ReadFramesAsync(cancellationToken).ConfigureAwait(false))
        {
            timeout.CancelAfter(RtspConnectionOptions.PictureTimeout);
            if (startedAt is null)
            {
                startedAt = timeProvider.GetTimestamp();
                var failure = _unprovenCount > 1 ? _failure : null;
                onChanged(true, failure);
                StartConnection(source.Format!, failure);
                _unprovenCount++;
            }
            else if (_unprovenCount > 0 && timeProvider.GetElapsedTime(startedAt.Value) >= ProvenAfter)
            {
                ProveConnection();
            }

            if (!TryPassOn(source.Format!, frame))
            {
                // It did not fail, so its problem must not stay while nobody watches.
                ProveConnection();
                return;
            }
        }
    }

    private void StartConnection(H264Format format, CameraException? failure)
    {
        lock (_lock)
        {
            _failure = failure;
            _format = new VideoFormat
            {
                Codec = format.Codec,
                Width = format.Width,
                Height = format.Height,
                ParameterSets = [format.SequenceParameterSet, format.PictureParameterSet]
            };

            RemoveViewers(viewer =>
            {
                var isOpen = viewer.TryOpen(_format);
                if (!isOpen)
                {
                    viewer.End();
                }

                return !isOpen;
            });
        }
    }

    /// <summary>
    /// Lets the delays start again, which must not happen with the first picture: a camera whose video always fails right after
    /// it would be connected, reported and logged every second.
    /// </summary>
    private void ProveConnection()
    {
        _unprovenCount = 0;
        CameraException? failure;
        lock (_lock)
        {
            failure = _failure;
            _failure = null;
            _failureCount = 0;
        }

        if (failure is not null)
        {
            onChanged(true, null);
        }
    }

    /// <summary>Hands a picture to everybody who waits for it. Returns false when nobody has watched for long enough.</summary>
    private bool TryPassOn(H264Format format, H264Frame frame)
    {
        var videoFrame = new VideoFrame
        {
            Units = frame.Slices,
            Timestamp = _clock.GetTime(frame.Timestamp),
            IsKeyFrame = frame.IsKeyFrame
        };

        lock (_lock)
        {
            if (frame.IsKeyFrame)
            {
                _nextKeyFrame?.SetResult((format, frame));
                _nextKeyFrame = null;
            }

            foreach (var viewer in _viewers)
            {
                viewer.Add(videoFrame, frame.Size);
            }

            return _viewers.Count > 0 || timeProvider.GetElapsedTime(_idleSince) < IdleTimeout;
        }
    }

    private void EndConnection()
    {
        lock (_lock)
        {
            _format = null;
            _nextKeyFrame?.SetResult(null);
            _nextKeyFrame = null;
        }

        if (stopping.IsCancellationRequested)
        {
            EndViewers();
        }
    }

    /// <summary>Lets everybody fail who waits for the opening, and returns the time until the next attempt.</summary>
    private TimeSpan Fail(CameraException failure)
    {
        lock (_lock)
        {
            _failure = failure;
            _failedAt = timeProvider.GetTimestamp();
            _retryDelay = TimeSpan.FromSeconds(RetrySeconds[Math.Min(_failureCount, RetrySeconds.Length - 1)]);
            _failureCount++;
            RemoveViewers(viewer => viewer.TryFail(failure));
            return _retryDelay;
        }
    }

    private void EndViewers()
    {
        lock (_lock)
        {
            foreach (var viewer in _viewers)
            {
                viewer.TryFail(CreateStoppedException());
                viewer.End();
            }

            _viewers.Clear();
            _isRunning = false;
        }
    }

    private static CameraException CreateStoppedException() =>
        new("The video has ended, because the camera was changed, stopped or removed.");
}
