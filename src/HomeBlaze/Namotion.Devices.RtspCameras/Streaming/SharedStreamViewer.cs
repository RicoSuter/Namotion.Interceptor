using System.Runtime.CompilerServices;
using System.Threading.Channels;
using HomeBlaze.Cameras.Abstractions.Video;

namespace Namotion.Devices.RtspCameras.Streaming;

/// <summary>
/// One viewer of a <see cref="SharedStream"/>, with the frames that wait for it. The internal members are called by the
/// stream inside its lock, which also guards the fields, because a reader must not take a frame while the frames before it
/// are dropped.
/// </summary>
internal sealed class SharedStreamViewer(Lock streamLock, Action<SharedStreamViewer> leave) : IVideoStream
{
    // For all viewers together, because each one waits for the newest frames and these are shared.
    private const int MaximumFrames = 60;
    private const int MaximumBytes = 16 * 1024 * 1024;

    // Only holds the frames and wakes the reader. The limits are checked here, because it cannot drop up to a key frame.
    private readonly Channel<(VideoFrame Frame, int Size)> _frames = Channel.CreateUnbounded<(VideoFrame Frame, int Size)>();
    private readonly TaskCompletionSource<CameraException?> _opening = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private VideoFormat? _format;
    private int _bytes;
    private bool _needsKeyFrame = true;

    /// <summary>Completes when the video runs, or with the failure when it does not. It never throws, so it can be abandoned.</summary>
    internal Task<CameraException?> Opening => _opening.Task;

    public VideoFormat Format => _format ?? throw new InvalidOperationException("The video is not open yet.");

    public async IAsyncEnumerable<VideoFrame> ReadFramesAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        while (await _frames.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
        {
            while (TryTake() is { } frame)
            {
                yield return frame;
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        leave(this);
        return ValueTask.CompletedTask;
    }

    /// <summary>Lets the viewer start with a video that runs. Returns false when it already watches another format.</summary>
    internal bool TryOpen(VideoFormat format)
    {
        if (_format is not null)
        {
            return _format.ParameterSets.Zip(format.ParameterSets).All(sets => sets.First.Span.SequenceEqual(sets.Second.Span));
        }

        _format = format;
        _opening.SetResult(null);
        return true;
    }

    /// <summary>Lets the opening fail. Returns false when the viewer already watches.</summary>
    internal bool TryFail(CameraException failure) => _opening.TrySetResult(failure);

    /// <summary>Hands out a frame, or drops all that wait when the viewer is too slow.</summary>
    internal void Add(VideoFrame frame, int size)
    {
        if (_frames.Reader.Count >= MaximumFrames || _bytes + size > MaximumBytes)
        {
            Drop();
        }

        if (_needsKeyFrame && !frame.IsKeyFrame)
        {
            return;
        }

        _needsKeyFrame = false;
        _bytes += size;
        _frames.Writer.TryWrite((frame, size));
    }

    /// <summary>Drops all frames that wait. The next one is a key frame.</summary>
    internal void Drop()
    {
        while (_frames.Reader.TryRead(out _))
        {
            // Dropped.
        }

        _bytes = 0;
        _needsKeyFrame = true;
    }

    /// <summary>Ends the reader after the frames that wait.</summary>
    internal void End() => _frames.Writer.TryComplete();

    private VideoFrame? TryTake()
    {
        lock (streamLock)
        {
            if (!_frames.Reader.TryRead(out var waiting))
            {
                return null;
            }

            _bytes -= waiting.Size;
            return waiting.Frame;
        }
    }
}
