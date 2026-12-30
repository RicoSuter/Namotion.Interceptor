using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Namotion.Devices.RtspCameras.H264;

namespace Namotion.Devices.RtspCameras.Rtsp;

/// <summary>Pictures that wait for a single reader, at most 64 and 16 MB.</summary>
internal sealed class FrameQueue
{
    private const int MaximumFrames = 64;
    private const int MaximumBytes = 16 * 1024 * 1024;

    private readonly Channel<H264Frame> _frames = Channel.CreateBounded<H264Frame>(MaximumFrames);
    private int _bytes;

    /// <summary>Returns false when the queue is full or has ended. No other picture may be added then.</summary>
    public bool TryAdd(H264Frame frame) =>
        Interlocked.Add(ref _bytes, GetSize(frame)) <= MaximumBytes && _frames.Writer.TryWrite(frame);

    /// <summary>Lets the reader fail after the pictures that are already in the queue. Only the first call counts.</summary>
    public void End(CameraException failure) => _frames.Writer.TryComplete(failure);

    public async IAsyncEnumerable<H264Frame> ReadAllAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var frame in _frames.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            Interlocked.Add(ref _bytes, -GetSize(frame));
            yield return frame;
        }
    }

    private static int GetSize(H264Frame frame) => frame.Slices.Sum(slice => slice.Length);
}
