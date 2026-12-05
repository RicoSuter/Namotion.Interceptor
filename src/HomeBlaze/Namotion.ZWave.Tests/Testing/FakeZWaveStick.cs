using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Namotion.Interceptor.Testing;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Transport;

namespace Namotion.ZWave.Tests.Testing;

/// <summary>
/// A scripted Z-Wave controller for tests.
/// </summary>
internal sealed class FakeZWaveStick : IZWaveTransport
{
    private readonly Lock _lock = new();
    private readonly FrameParser _parser = new();
    private readonly List<ParsedFrame> _receivedFrames = [];
    private readonly Dictionary<byte, byte[]> _responses = [];
    private readonly Queue<byte> _acknowledgements = new();
    private FakeSerialStream? _stream;
    private int _hungWriteCount;

    /// <summary>
    /// Whether request frames are acknowledged when no other acknowledgement is queued.
    /// </summary>
    public bool AcknowledgesFrames { get; set; } = true;

    /// <summary>
    /// Whether the host's writes fail with an <see cref="IOException"/>.
    /// </summary>
    public bool FailWrites { get; set; }

    /// <summary>
    /// Whether the host's writes never complete. Like a serial port, a hung write ignores cancellation and fails
    /// with an <see cref="IOException"/> only when the stream is closed.
    /// </summary>
    public bool HangWrites { get; set; }

    /// <summary>
    /// The number of writes that hang because of <see cref="HangWrites"/>.
    /// </summary>
    public int HungWriteCount => Volatile.Read(ref _hungWriteCount);

    /// <summary>
    /// When set, the stream's <see cref="Stream.DisposeAsync"/> waits for this task before it closes the stream.
    /// </summary>
    public Task? DisposeGate { get; init; }

    /// <summary>
    /// Whether disposing the stream throws without closing it, as closing an unplugged serial port can.
    /// </summary>
    public bool ThrowsOnDispose { get; init; }

    /// <summary>
    /// Chooses how a request frame is acknowledged, when no acknowledgement is queued; null for the default of
    /// <see cref="AcknowledgesFrames"/>. Called under the stick's lock. <see cref="SendToHost"/> and <see cref="SendFrame"/>
    /// work from it, as the lock is reentrant, but push their bytes ahead of this request's own ACK.
    /// </summary>
    public Func<DataFrame, FakeAcknowledgement?>? AcknowledgementHandler { get; set; }

    /// <summary>
    /// Answers each acknowledged request frame: the returned frames are sent to the host in order after the ACK, in place
    /// of the fixed response of the function. Returning null falls back to the fixed response. Called under the stick's
    /// lock. <see cref="SendToHost"/> and <see cref="SendFrame"/> work from it, as the lock is reentrant, but push their
    /// bytes ahead of this request's own ACK.
    /// </summary>
    public Func<DataFrame, IReadOnlyList<byte[]>?>? RequestHandler { get; set; }

    public bool IsDisposed => _stream?.IsDisposed == true;

    /// <summary>
    /// Whether a stream was opened and is not disposed yet.
    /// </summary>
    public bool HasOpenStream => _stream is { IsDisposed: false };

    public IReadOnlyList<ParsedFrame> ReceivedFrames
    {
        get
        {
            lock (_lock)
            {
                return _receivedFrames.ToArray();
            }
        }
    }

    public IReadOnlyList<DataFrame> ReceivedDataFrames =>
        ReceivedFrames.Where(frame => frame.Kind == FrameKind.Data).Select(frame => frame.Data).ToArray();

    public int ReceivedAckCount => ReceivedFrames.Count(frame => frame.Kind == FrameKind.Ack);

    public int ReceivedNakCount => ReceivedFrames.Count(frame => frame.Kind == FrameKind.Nak);

    /// <summary>
    /// Creates a stick that answers the startup requests like a 500-series static controller
    /// with home ID 0xC0FFEE01, own node ID 1 and the nodes 1, 2 and 5, which GetNodeProtocolInfo all reports as
    /// listening binary switches.
    /// </summary>
    public static FakeZWaveStick CreateWithController()
    {
        var stick = new FakeZWaveStick();
        stick.SetResponse(FunctionId.GetControllerVersion, [.. "Z-Wave 4.05"u8, 0x00, 0x01]);
        stick.SetResponse(FunctionId.GetControllerId, 0xC0, 0xFF, 0xEE, 0x01, 0x01);

        stick.SetResponse(FunctionId.GetSerialApiCapabilities, [0x01, 0x02, 0x00, 0x86, 0x00, 0x01, 0x00, 0x5A, .. new byte[32]]);

        var nodeBitmask = new byte[29];
        nodeBitmask[0] = 0b0001_0011;
        stick.SetResponse(FunctionId.GetSerialApiInitData, [0x05, 0x08, 29, .. nodeBitmask, 0x05, 0x00]);
        stick.SetResponse(FunctionId.GetControllerCapabilities, 0x1C);
        stick.SetResponse(FunctionId.GetNodeProtocolInfo, 0xD3, 0x9C, 0x01, 0x04, 0x10, 0x01);
        return stick;
    }

    public void SetResponse(byte function, params byte[] payload)
    {
        lock (_lock)
        {
            _responses[function] = payload;
        }
    }

    /// <summary>
    /// Queues a header (ACK, NAK or CAN) that answers the next request frame instead of the default ACK.
    /// A request answered with NAK or CAN gets no response frame.
    /// </summary>
    public void EnqueueAcknowledgement(byte header)
    {
        lock (_lock)
        {
            _acknowledgements.Enqueue(header);
        }
    }

    public ValueTask<Stream> OpenAsync(CancellationToken cancellationToken)
    {
        _stream = new FakeSerialStream(this);
        return ValueTask.FromResult<Stream>(_stream);
    }

    /// <summary>
    /// Opens the stick and creates a driver on it, on a <see cref="FakeTimeProvider"/> unless a time provider is given.
    /// </summary>
    public async Task<SerialApiDriver> CreateDriverAsync(TimeProvider? timeProvider = null, ILogger? logger = null)
    {
        var stream = await OpenAsync(CancellationToken.None);
        var options = new ZWaveControllerOptions { TimeProvider = timeProvider ?? new FakeTimeProvider() };
        return new SerialApiDriver(stream, options, logger ?? NullLogger.Instance);
    }

    /// <summary>
    /// Creates and starts a driver on the stick, and waits until the startup NAK was written.
    /// </summary>
    public async Task<SerialApiDriver> StartDriverAsync(TimeProvider? timeProvider = null, ILogger? logger = null)
    {
        var driver = await CreateDriverAsync(timeProvider, logger);
        driver.Start();
        await AsyncTestHelpers.WaitUntilAsync(() => ReceivedNakCount == 1);
        return driver;
    }

    /// <summary>
    /// Pushes bytes to the host after any replies the stick is pushing for a request it handles.
    /// </summary>
    public void SendToHost(params byte[] bytes)
    {
        lock (_lock)
        {
            GetStream().Push(bytes);
        }
    }

    public void SendFrame(FrameType type, byte function, params byte[] payload) =>
        SendToHost(FrameEncoder.Encode(type, function, payload));

    /// <summary>
    /// Ends the stream, as an unplugged stick does.
    /// </summary>
    public void Disconnect() => GetStream().EndOfStream();

    /// <summary>
    /// Makes the host's pending and later reads throw, as a serial port does when its device fails.
    /// </summary>
    public void FailReads(Exception exception) => GetStream().FailReads(exception);

    internal void OnHungWrite() => Interlocked.Increment(ref _hungWriteCount);

    internal void OnHostWrite(ReadOnlySpan<byte> bytes)
    {
        var replies = new List<byte[]>();

        // The replies are pushed under the lock, which SendToHost takes as well, so that a test that sees a received frame,
        // or that a request handler signaled, knows its ACK and response are on the line before anything the test sends
        // itself, such as a callback.
        lock (_lock)
        {
            _parser.Append(bytes);
            while (_parser.TryRead(out var frame))
            {
                _receivedFrames.Add(frame);
                if (frame.Kind == FrameKind.Data && frame.Data.Type == FrameType.Request)
                {
                    AddReplies(frame.Data, replies);
                }
            }

            foreach (var reply in replies)
            {
                GetStream().Push(reply);
            }
        }
    }

    // Called under the lock.
    private void AddReplies(DataFrame request, List<byte[]> replies)
    {
        if (_acknowledgements.TryDequeue(out var header))
        {
            replies.Add([header]);
            if (header != FrameHeader.Ack)
            {
                return;
            }
        }
        else
        {
            var acknowledgement = AcknowledgementHandler?.Invoke(request) ?? (AcknowledgesFrames ? FakeAcknowledgement.Ack : FakeAcknowledgement.NotReceived);
            if (!TryAcknowledge(acknowledgement, replies))
            {
                return;
            }
        }

        if (RequestHandler?.Invoke(request) is { } handled)
        {
            replies.AddRange(handled);
        }
        else if (_responses.TryGetValue(request.Function, out var payload))
        {
            replies.Add(FrameEncoder.Encode(FrameType.Response, request.Function, payload));
        }
    }

    // Returns whether the stick executes the request.
    private static bool TryAcknowledge(FakeAcknowledgement acknowledgement, List<byte[]> replies)
    {
        switch (acknowledgement)
        {
            case FakeAcknowledgement.Ack:
                replies.Add([FrameHeader.Ack]);
                return true;
            case FakeAcknowledgement.Nak:
                replies.Add([FrameHeader.Nak]);
                return false;
            default:
                return acknowledgement == FakeAcknowledgement.Lost;
        }
    }

    private FakeSerialStream GetStream() =>
        _stream ?? throw new InvalidOperationException("The fake stick has not been opened.");
}

/// <summary>How the fake stick acknowledges a request frame.</summary>
internal enum FakeAcknowledgement
{
    /// <summary>It sends the ACK and executes the request.</summary>
    Ack,

    /// <summary>It sends a NAK and does not execute the request.</summary>
    Nak,

    /// <summary>It executes the request, but its ACK gets lost on the line.</summary>
    Lost,

    /// <summary>It does not receive the request, so it neither answers nor executes it.</summary>
    NotReceived
}
