using System.IO.Pipelines;

namespace Namotion.ZWave.Transport.Unix;

/// <summary>
/// The stream of an open serial port on Linux or macOS. Its thread sleeps until bytes arrive, where the stream of
/// <see cref="System.IO.Ports.SerialPort"/> polls the port every millisecond while a read is pending.
/// </summary>
/// <remarks>
/// Reads and writes throw an <see cref="IOException"/> once the port is gone, such as after its stick was unplugged.
/// </remarks>
internal sealed class UnixSerialStream : Stream
{
    /// <summary>The name of the receiving thread, at most 15 characters, as Linux cuts off the rest.</summary>
    public const string ThreadName = "Z-Wave serial";

    private static readonly TimeSpan FullBufferDelay = TimeSpan.FromMilliseconds(1);

    private readonly string _portName;
    private readonly UnixHandle _port;
    private readonly UnixHandle _stopReceiver;
    private readonly UnixHandle _stopSender;
    private readonly Thread _receiver;
    private readonly Stream _received;
    private int _disposed;

    /// <summary>Takes ownership of the port, which is configured already, and starts to receive.</summary>
    public UnixSerialStream(string portName, UnixHandle port)
    {
        _portName = portName;
        _port = port;
        (_stopReceiver, _stopSender) = UnixSerialPort.CreateSignal();
        UnixSerialPort.SetExclusive(port);

        // Without a threshold a flush never waits, so that the receiver always sees the stop signal.
        var pipe = new Pipe(new PipeOptions(pauseWriterThreshold: 0, resumeWriterThreshold: 0, useSynchronizationContext: false));
        _received = pipe.Reader.AsStream();
        _receiver = new Thread(() => pipe.Writer.Complete(Receive(pipe.Writer))) { IsBackground = true, Name = ThreadName };
        _receiver.Start();
    }

    public override bool CanRead => true;

    public override bool CanWrite => true;

    public override bool CanSeek => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => _received.Read(buffer, offset, count);

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        _received.ReadAsync(buffer, offset, count, cancellationToken);

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        _received.ReadAsync(buffer, cancellationToken);

    public override void Write(byte[] buffer, int offset, int count) =>
        WriteAsync(buffer.AsMemory(offset, count), CancellationToken.None).AsTask().GetAwaiter().GetResult();

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        while (!buffer.IsEmpty)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var count = UnixSerialPort.Write(_port, buffer.Span);
            if (count >= 0)
            {
                buffer = buffer[(int)count..];
            }
            else if (!UnixSerialPort.IsTransientError())
            {
                throw UnixSerialPort.CreateException($"Writing to the serial port {_portName} failed");
            }

            if (count <= 0)
            {
                await Task.Delay(FullBufferDelay, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public override void Flush()
    {
        // Each write goes to the port directly.
    }

    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing && Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            // The receiver uses the descriptors of both handles, so they close only after it ended.
            UnixSerialPort.Signal(_stopSender);
            _receiver.Join();
            _stopReceiver.Dispose();
            _stopSender.Dispose();

            UnixSerialPort.ClearExclusive(_port);
            _port.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>Receives until the stream is disposed or the port fails, and returns the exception for the reads after that.</summary>
    private Exception Receive(PipeWriter writer)
    {
        Span<UnixSerialPort.PollDescriptor> descriptors = [new(_port), new(_stopReceiver)];
        while (true)
        {
            if (UnixSerialPort.Wait(descriptors) < 0)
            {
                if (UnixSerialPort.IsTransientError())
                {
                    continue;
                }

                return UnixSerialPort.CreateException($"Waiting for the serial port {_portName} failed");
            }

            if (descriptors[1].HasEvent)
            {
                return new ObjectDisposedException(nameof(UnixSerialStream));
            }

            if (ReceiveAvailable(writer, descriptors[0].HasFailed) is { } failure)
            {
                return failure;
            }
        }
    }

    private IOException? ReceiveAvailable(PipeWriter writer, bool hasFailed)
    {
        var count = UnixSerialPort.Read(_port, writer.GetSpan());
        if (count > 0)
        {
            writer.Advance((int)count);
            _ = writer.FlushAsync().AsTask();
            return null;
        }

        if (count < 0 && !UnixSerialPort.IsTransientError())
        {
            return UnixSerialPort.CreateException($"Reading from the serial port {_portName} failed");
        }

        // A failed port never has to be waited for, so going on would keep the thread busy for ever.
        return count == 0 || hasFailed ? new IOException($"The serial port {_portName} was disconnected.") : null;
    }
}
