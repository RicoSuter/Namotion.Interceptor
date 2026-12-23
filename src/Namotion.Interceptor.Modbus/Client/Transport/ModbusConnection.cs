using System.Buffers.Binary;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using Namotion.Interceptor.Modbus.Mapping;

namespace Namotion.Interceptor.Modbus.Client.Transport;

/// <summary>
/// One Modbus TCP connection serving one read at a time: a <see cref="ReadAsync"/> started while another is in flight
/// throws <see cref="InvalidOperationException"/>. <see cref="Dispose"/> may be called concurrently to abort an
/// in-flight read or to end the pause of a read waiting to send; a read whose pause is ended this way throws
/// <see cref="ObjectDisposedException"/>.
/// </summary>
/// <remarks>
/// A reply is matched to its request by transaction ID; replies with another transaction ID, such as late replies to
/// an earlier request, are skipped until the matching one arrives or the request times out.
/// </remarks>
internal sealed class ModbusConnection : IModbusRegisterReader, IDisposable
{
    private const int RequestLength = 12;

    // The MBAP header up to and including the unit ID.
    private const int HeaderLength = 7;

    // The longest PDU of a reply: function code, byte count and 250 data bytes (125 registers or 2000 bits).
    private const int MaximumPduLength = 253;

    private readonly TcpClient _tcpClient;
    private readonly NetworkStream _stream;
    private readonly TimeSpan _requestTimeout;
    private readonly TimeProvider _timeProvider;
    private readonly byte[] _request = new byte[RequestLength];
    private readonly byte[] _header = new byte[HeaderLength];

    // Returned to the caller as the read's result and overwritten by the next read.
    private readonly byte[] _pdu = new byte[MaximumPduLength];

    // Reused by every request of this connection and replaced only after it fired.
    private CancellationTokenSource _timeoutSource = new();

    // Canceled by Dispose to end a pause. A read that reaches it after Dispose throws ObjectDisposedException.
    private readonly CancellationTokenSource _disposeSource = new();

    // Starts at a random value, so a late reply meant for an earlier connection to the same device is unlikely to match.
    private ushort _transactionId = (ushort)Random.Shared.Next(ushort.MaxValue + 1);
    private int _disposed;
    private int _isReading;
    private bool _hasCompletedRequest;
    private long _lastRequestEndTimestamp;
    // Ticks, read and written with Volatile so a TimeSpan is never torn and a change is seen by the next read.
    private long _requestDelayTicks;

    private ModbusConnection(TcpClient tcpClient, TimeSpan requestTimeout, TimeProvider timeProvider)
    {
        _tcpClient = tcpClient;
        _stream = tcpClient.GetStream();
        _requestTimeout = requestTimeout;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Gets or sets the minimum time from the end of one request to the start of the next; the first request of the
    /// connection is never delayed. A change applies from the next read on.
    /// </summary>
    public TimeSpan RequestDelay
    {
        get => TimeSpan.FromTicks(Volatile.Read(ref _requestDelayTicks));
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, TimeSpan.Zero);
            Volatile.Write(ref _requestDelayTicks, value.Ticks);
        }
    }

    public static async Task<ModbusConnection> ConnectAsync(
        string host, int port, TimeSpan requestTimeout, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        var tcpClient = new TcpClient { NoDelay = true };
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(requestTimeout);
        try
        {
            await tcpClient.ConnectAsync(host, port, timeoutSource.Token).ConfigureAwait(false);
            return new ModbusConnection(tcpClient, requestTimeout, timeProvider);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            tcpClient.Dispose();
            throw new TimeoutException($"Connecting to {host}:{port} did not complete within {requestTimeout}.", exception);
        }
        catch
        {
            tcpClient.Dispose();
            throw;
        }
    }

    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder<>))]
    public async ValueTask<ReadOnlyMemory<byte>> ReadAsync(
        byte unitId, ModbusAddressSpace space, int address, int count, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        var functionCode = GetFunctionCode(space);
        var isBitSpace = space.IsBitSpace();
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, isBitSpace ? ModbusReadPlanner.MaximumBitsPerRequest : ModbusReadPlanner.MaximumRegistersPerRequest);
        ArgumentOutOfRangeException.ThrowIfNegative(address);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(address, ModbusAddressSpaceExtensions.AddressCount - count);

        // The request, header and reply buffers are shared by all reads of this connection.
        if (Interlocked.CompareExchange(ref _isReading, 1, 0) != 0)
        {
            throw new InvalidOperationException("A read is already in progress on this Modbus connection.");
        }

        var timeoutSource = _timeoutSource;
        var registration = default(CancellationTokenRegistration);
        var isRequestSent = false;
        try
        {
            // Nothing is sent yet, so a cancellation here leaves the stream in step and the connection usable.
            await WaitForRequestDelayAsync(cancellationToken).ConfigureAwait(false);

            timeoutSource.CancelAfter(_requestTimeout);
            registration = cancellationToken.UnsafeRegister(
                static state => ((CancellationTokenSource)state!).Cancel(), timeoutSource);

            var transactionId = unchecked(++_transactionId);
            WriteRequest(transactionId, unitId, functionCode, address, count);
            isRequestSent = true;
            await _stream.WriteAsync(_request, timeoutSource.Token).ConfigureAwait(false);

            // Bits are packed eight to a byte, the last byte padded with zeros; registers take two bytes each.
            var expectedByteCount = isBitSpace ? (count + 7) / 8 : count * 2;
            var pduLength = await ReceiveReplyAsync(transactionId, timeoutSource.Token).ConfigureAwait(false);
            return GetData(unitId, functionCode, expectedByteCount, pduLength);
        }
        catch (Exception exception) when (timeoutSource.IsCancellationRequested && exception is not (ModbusResponseException or ModbusProtocolException))
        {
            // A canceled read may have consumed part of a reply, so the stream is out of step and the connection unusable.
            Dispose();
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException($"The Modbus request did not complete within {_requestTimeout}.", exception);
        }
        catch (InvalidDataException exception)
        {
            Dispose();
            throw new IOException(exception.Message, exception);
        }
        finally
        {
            if (isRequestSent)
            {
                _lastRequestEndTimestamp = _timeProvider.GetTimestamp();
                _hasCompletedRequest = true;
            }

            await registration.DisposeAsync().ConfigureAwait(false);
            if (!timeoutSource.TryReset())
            {
                _timeoutSource = new CancellationTokenSource();
                timeoutSource.Dispose();
            }

            // Released last so the next read sees the replaced timeout source.
            Volatile.Write(ref _isReading, 0);
        }
    }

    private async Task WaitForRequestDelayAsync(CancellationToken cancellationToken)
    {
        var requestDelay = RequestDelay;
        if (requestDelay > TimeSpan.Zero && _hasCompletedRequest)
        {
            var remaining = requestDelay - _timeProvider.GetElapsedTime(_lastRequestEndTimestamp);
            if (remaining > TimeSpan.Zero)
            {
                // Linked only when a pause is due, so reads that need none allocate nothing for it.
                using var pauseSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _disposeSource.Token);
                try
                {
                    await Task.Delay(remaining, _timeProvider, pauseSource.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new ObjectDisposedException(GetType().FullName);
                }
            }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        // Canceling ends a read waiting in its pause; closing the socket aborts a read in flight. The timeout source is
        // left to the in-flight read, which still resets or replaces it; it never creates a wait handle, so it holds
        // nothing that needs disposing.
        _disposeSource.Cancel();
        _disposeSource.Dispose();
        _tcpClient.Dispose();
    }

    private static byte GetFunctionCode(ModbusAddressSpace space) => space switch
    {
        ModbusAddressSpace.Coil => 1,
        ModbusAddressSpace.DiscreteInput => 2,
        ModbusAddressSpace.HoldingRegister => 3,
        ModbusAddressSpace.InputRegister => 4,
        _ => throw new ArgumentOutOfRangeException(nameof(space), space, null)
    };

    private void WriteRequest(ushort transactionId, byte unitId, byte functionCode, int address, int count)
    {
        var request = _request.AsSpan();
        BinaryPrimitives.WriteUInt16BigEndian(request, transactionId);
        BinaryPrimitives.WriteUInt16BigEndian(request[2..], 0);
        BinaryPrimitives.WriteUInt16BigEndian(request[4..], 6);
        request[6] = unitId;
        request[7] = functionCode;
        BinaryPrimitives.WriteUInt16BigEndian(request[8..], (ushort)address);
        BinaryPrimitives.WriteUInt16BigEndian(request[10..], (ushort)count);
    }

    // Reads whole frames until one carries the transaction ID; returns the length of its PDU, which is in _pdu.
    // Throws InvalidDataException for a frame that cannot be delimited, after which the stream is out of step.
    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder<>))]
    private async ValueTask<int> ReceiveReplyAsync(ushort transactionId, CancellationToken cancellationToken)
    {
        while (true)
        {
            await _stream.ReadExactlyAsync(_header, cancellationToken).ConfigureAwait(false);
            var protocolId = BinaryPrimitives.ReadUInt16BigEndian(_header.AsSpan(2));
            var pduLength = BinaryPrimitives.ReadUInt16BigEndian(_header.AsSpan(4)) - 1;
            if (protocolId != 0 || pduLength is < 2 or > MaximumPduLength)
            {
                throw new InvalidDataException(
                    $"The Modbus device sent a malformed frame (protocol ID {protocolId}, length {pduLength + 1}).");
            }

            await _stream.ReadExactlyAsync(_pdu.AsMemory(0, pduLength), cancellationToken).ConfigureAwait(false);
            if (BinaryPrimitives.ReadUInt16BigEndian(_header) == transactionId)
            {
                return pduLength;
            }
        }
    }

    private ReadOnlyMemory<byte> GetData(byte unitId, byte functionCode, int expectedByteCount, int pduLength)
    {
        if (_header[6] != unitId)
        {
            throw new ModbusProtocolException($"The Modbus reply came from unit {_header[6]} instead of unit {unitId}.");
        }

        if (_pdu[0] == (functionCode | 0x80))
        {
            throw new ModbusResponseException(_pdu[1], $"The Modbus device answered function {functionCode} with exception code {_pdu[1]}.");
        }

        if (_pdu[0] != functionCode)
        {
            throw new ModbusProtocolException($"The Modbus reply has function code {_pdu[0]} instead of {functionCode}.");
        }

        if (_pdu[1] != expectedByteCount || pduLength != 2 + expectedByteCount)
        {
            throw new ModbusProtocolException(
                $"The Modbus reply to function {functionCode} has {pduLength - 2} data bytes instead of {expectedByteCount}.");
        }

        return _pdu.AsMemory(2, expectedByteCount);
    }
}
