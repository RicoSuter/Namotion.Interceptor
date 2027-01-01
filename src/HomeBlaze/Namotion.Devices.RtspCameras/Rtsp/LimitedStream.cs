using System.Runtime.CompilerServices;

namespace Namotion.Devices.RtspCameras.Rtsp;

/// <summary>
/// The stream of a connection to a camera. Reading fails after 32 kB without a call of <see cref="ResetLimit"/>, or after
/// 256 kB once <see cref="AllowVideo"/> was called, because SharpRTSP keeps the headers of a message without a limit and
/// needs quadratic memory to join repeated ones. <paramref name="onClosed"/> is called with each
/// disposal, which can happen several times.
/// </summary>
internal sealed class LimitedStream(Stream inner, Action onClosed) : Stream
{
    private const int MaximumHeaderLength = 16 * 1024; // With what is read ahead, about 4 kB

    private int _maximumBytesPerMessage = 32 * 1024;
    private int _bytesSinceMessage;

    /// <summary>Whether the other side has closed the connection.</summary>
    public bool HasEnded { get; private set; }

    public override bool CanRead => true;

    public override bool CanWrite => true;

    public override bool CanSeek => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <summary>
    /// Call this after an answer to a request or a packet of data, before the next read. Throws when much more was read than
    /// its content of <paramref name="length"/> bytes, because other messages count as well, also those that SharpRTSP drops
    /// without an event.
    /// </summary>
    public void ResetLimit(int length)
    {
        if (_bytesSinceMessage > length + MaximumHeaderLength)
        {
            throw new InvalidDataException("Too much data before a message.");
        }

        _bytesSinceMessage = 0;
    }

    /// <summary>Call this before the camera sends video, whose packets have up to 64 kB and are read ahead.</summary>
    public void AllowVideo() => _maximumBytesPerMessage = 256 * 1024;

    // Runs several times per picture for as long as somebody watches, so it does not allocate.
    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder<>))]
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        int count;
        try
        {
            count = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException)
        {
            HasEnded = true;
            throw;
        }

        HasEnded = count == 0;
        _bytesSinceMessage += count;
        return _bytesSinceMessage <= _maximumBytesPerMessage
            ? count
            : throw new InvalidDataException("Too much data without a complete message.");
    }

    public override void Write(ReadOnlySpan<byte> buffer) => inner.Write(buffer);

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    public override void Flush() => inner.Flush();

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            onClosed();
            inner.Dispose();
        }

        base.Dispose(disposing);
    }
}
