using HomeBlaze.Cameras.Abstractions.Video;
using Namotion.Interceptor.Testing;

namespace Namotion.Devices.RtspCameras.Tests.Testing;

/// <summary>Reads a video frame by frame.</summary>
internal sealed class TestVideoViewer(IVideoStream stream) : IAsyncDisposable
{
    private readonly IAsyncEnumerator<VideoFrame> _frames = stream.ReadFramesAsync(CancellationToken.None).GetAsyncEnumerator();

    public VideoFormat Format => stream.Format;

    /// <summary>Returns the next frame, or null when the video has ended.</summary>
    public async Task<VideoFrame?> TryReadAsync() =>
        await _frames.MoveNextAsync().AsTask().WaitAsync(TestTimeouts.Default) ? _frames.Current : null;

    public async Task<VideoFrame> ReadAsync() => await TryReadAsync() ?? throw new InvalidOperationException("The video has ended.");

    /// <summary>Leaves the video, also while a frame is awaited.</summary>
    public ValueTask DisposeAsync() => stream.DisposeAsync();
}
