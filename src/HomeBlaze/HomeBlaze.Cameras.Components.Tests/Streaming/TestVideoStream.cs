using System.Threading.Channels;
using HomeBlaze.Cameras.Abstractions.Video;

namespace HomeBlaze.Cameras.Components.Tests.Streaming;

/// <summary>The video of one viewer of a <see cref="TestVideoProvider"/>.</summary>
internal sealed class TestVideoStream(string codec, Action<TestVideoStream> leave) : IVideoStream
{
    private readonly Channel<VideoFrame> _frames = Channel.CreateUnbounded<VideoFrame>();

    public VideoFormat Format { get; } = new()
    {
        Codec = codec,
        Width = 640,
        Height = 360,
        ParameterSets = [new byte[] { 0x67, 0x4D, 0x00, 0x32 }, new byte[] { 0x68, 0x01 }]
    };

    public bool IsEverythingRead => _frames.Reader.Count == 0;

    public IAsyncEnumerable<VideoFrame> ReadFramesAsync(CancellationToken cancellationToken) =>
        _frames.Reader.ReadAllAsync(cancellationToken);

    public void Add(VideoFrame frame) => _frames.Writer.TryWrite(frame);

    public void End() => _frames.Writer.TryComplete();

    public ValueTask DisposeAsync()
    {
        leave(this);
        return ValueTask.CompletedTask;
    }
}
