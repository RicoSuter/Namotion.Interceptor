using System.Threading.Channels;
using Namotion.Devices.RtspCameras.H264;

namespace Namotion.Devices.RtspCameras.Tests.Testing;

/// <summary>A connection in memory, whose pictures come from the test.</summary>
internal sealed class TestVideoConnection(H264Format format, Action onClosed) : IH264Source
{
    private readonly Channel<H264Frame> _frames = Channel.CreateUnbounded<H264Frame>();
    private int _isClosed;

    public H264Format Format => format;

    /// <summary>Holds the disposal until it is completed.</summary>
    public Task Closing { get; init; } = Task.CompletedTask;

    H264Format? IH264Source.Format => format;

    public IAsyncEnumerable<H264Frame> ReadFramesAsync(CancellationToken cancellationToken) => _frames.Reader.ReadAllAsync(cancellationToken);

    public void Send(uint timestamp, bool isKeyFrame = false, int size = 2) =>
        _frames.Writer.TryWrite(new H264Frame([new byte[size]], timestamp, isKeyFrame));

    public void Lose(string message = "The connection is lost.") => _frames.Writer.TryComplete(new CameraException(message));

    public async ValueTask DisposeAsync()
    {
        await Closing;
        if (Interlocked.Exchange(ref _isClosed, 1) == 0)
        {
            onClosed();
        }
    }
}
