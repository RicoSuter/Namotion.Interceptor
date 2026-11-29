using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace Namotion.ZWave.SerialApi;

/// <summary>
/// Runs the Serial API over a stream: one transaction in flight at a time, including the callback it expects, ACKs for
/// every received data frame, and unsolicited request frames handed to <see cref="UnsolicitedFrames"/>. Queued
/// transactions are written in their order, the immediate ones first.
/// </summary>
internal sealed class SerialApiDriver : IAsyncDisposable
{
    private readonly Stream _stream;
    private readonly FrameStream _frames;
    private readonly ZWaveControllerOptions _options;
    private readonly ILogger _logger;
    private readonly TransactionQueue _transactions = new();
    private readonly Channel<DataFrame> _unsolicitedFrames = Channel.CreateUnbounded<DataFrame>(
        new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _stopping = new();
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Start and the start of disposal are exclusive, so that disposal always awaits the loops Start created. A plain object
    // instead of Lock keeps the class within Sonar's coupling limit (S1200); it is taken once per connection.
    private readonly object _lifecycleLock = new();

    // Set by the send loop before its frame is written; the read loop completes its acknowledgement, response and callback.
    private volatile SerialApiTransaction? _inFlight;

    // Read and written only by the send loop, which assigns the IDs in the order the requests are written.
    private byte _lastCallbackId;

    private volatile ZWaveConnectionException? _failure;
    private Task _readLoop = Task.CompletedTask;
    private Task _sendLoop = Task.CompletedTask;
    private volatile bool _disposed;
    private bool _started;
    private Task? _disposal;

    // Closes the stream once, on a pool thread, for the first of Fail and disposal; the other awaits the same close.
    private readonly Lazy<Task> _streamClosing;

    public SerialApiDriver(Stream stream, ZWaveControllerOptions options, ILogger logger)
    {
        _stream = stream;
        _streamClosing = new Lazy<Task>(() => Task.Run(CloseStreamAsync, CancellationToken.None));
        _frames = new FrameStream(stream, options, logger);
        _options = options;
        _logger = logger;
    }

    /// <summary>
    /// Completes when the driver is disposed, and faults with <see cref="ZWaveConnectionException"/> when the connection
    /// fails; the driver then closes the stream by itself, and disposing awaits that close. Each request the failure ends
    /// fails with its own <see cref="ZWaveConnectionException"/> around it.
    /// </summary>
    public Task Completion => _completion.Task;

    /// <summary>
    /// The request frames the controller sent on its own, in their order: ApplicationCommandHandler, its bridge variant and
    /// ApplicationUpdate, also when such a frame is the callback of the transaction in flight. Any other request frame that
    /// no transaction expects is logged at Debug and dropped. Completes when the driver fails or is disposed.
    /// </summary>
    /// <remarks>
    /// The channel is unbounded: its single reader must keep up and must never block, or the frames accumulate in memory.
    /// </remarks>
    public ChannelReader<DataFrame> UnsolicitedFrames => _unsolicitedFrames.Reader;

    /// <summary>
    /// Starts the read and send loops. The send loop first writes a NAK; when that fails, <see cref="Completion"/> faults.
    /// </summary>
    /// <exception cref="InvalidOperationException">The driver was already started.</exception>
    /// <exception cref="ObjectDisposedException">The driver was disposed.</exception>
    public void Start()
    {
        lock (_lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_started)
            {
                throw new InvalidOperationException("The Z-Wave driver was already started.");
            }

            _started = true;
            _readLoop = Task.Run(ReadLoopAsync, CancellationToken.None);
            _sendLoop = Task.Run(SendLoopAsync, CancellationToken.None);
        }
    }

    /// <summary>
    /// Sends a request and returns the controller's response frame.
    /// </summary>
    public Task<DataFrame> SendRequestAsync(byte function, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken) =>
        Enqueue(new SerialApiTransaction(function, payload, expectsResponse: true, callback: null, cancellationToken));

    /// <summary>
    /// Sends a request that the controller only acknowledges.
    /// </summary>
    public Task SendCommandAsync(byte function, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken) =>
        Enqueue(new SerialApiTransaction(function, payload, expectsResponse: false, callback: null, cancellationToken));

    /// <summary>
    /// Sends a request that is answered with a response and then a callback, and returns the callback, or <c>null</c> when
    /// the response says the controller did not accept the request (no callback follows then). The next request is written
    /// only once the callback arrived or timed out, also when the caller canceled. An <paramref name="immediate"/> request is
    /// written before the other requests queued before it, but after the transaction in flight, which is never preempted.
    /// </summary>
    /// <exception cref="ZWaveTimeoutException">The ACK, the response or the callback did not arrive in time; the connection stays up.</exception>
    public async Task<DataFrame?> SendCallbackRequestAsync(byte function, ReadOnlyMemory<byte> payload, SerialApiCallback callback, bool immediate, CancellationToken cancellationToken)
    {
        var transaction = new SerialApiTransaction(function, payload, expectsResponse: true, callback, cancellationToken) { IsImmediate = immediate };
        var frame = await Enqueue(transaction).ConfigureAwait(false);
        return frame.Type == FrameType.Response ? null : frame;
    }

    private Task<DataFrame> Enqueue(SerialApiTransaction transaction)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!_transactions.TryWrite(transaction))
        {
            transaction.Fail(CreateStoppedException());
        }

        return transaction.Task;
    }

    private async Task SendLoopAsync()
    {
        var stopping = _stopping.Token;
        try
        {
            // A NAK makes the controller drop a frame it had partially received, so both sides start in sync.
            await WriteAsync(FrameStream.Nak, stopping).ConfigureAwait(false);

            while (await _transactions.TakeNextAsync(stopping).ConfigureAwait(false) is { } transaction)
            {
                await RunAsync(transaction, stopping).ConfigureAwait(false);

                // Fail and disposal fail what is still queued, and this loop what it moved into the lanes.
                if (stopping.IsCancellationRequested || _failure is not null)
                {
                    return;
                }
            }
        }
        catch (Exception) when (stopping.IsCancellationRequested || _failure is not null)
        {
            // Disposed or failed while writing the startup NAK or waiting for the next transaction. A Fail that lost the race
            // to another loop's Fail returns before that one has canceled the token, so the stored failure counts as well.
        }
        finally
        {
            // Neither Fail nor disposal reaches the lanes, so the loop fails what it took from the queue itself.
            while (_transactions.TryTakeFromLanes(out var transaction))
            {
                transaction.Fail(CreateStoppedException());
            }
        }
    }

    // Completes the transaction in every case.
    private async Task RunAsync(SerialApiTransaction transaction, CancellationToken stopping)
    {
        if (transaction.IsCompleted)
        {
            return;
        }

        if (_failure is not null)
        {
            transaction.Fail(CreateStoppedException());
            return;
        }

        try
        {
            transaction.Complete(await ExecuteAsync(transaction, stopping).ConfigureAwait(false));
        }
        catch (Exception) when (stopping.IsCancellationRequested || _failure is not null)
        {
            // Also a write that a closed stream ended with an I/O error: the caller sees why the driver stopped.
            transaction.Fail(CreateStoppedException());
        }
        catch (Exception exception)
        {
            transaction.Fail(exception);
        }
    }

    private async Task<DataFrame> ExecuteAsync(SerialApiTransaction transaction, CancellationToken stopping)
    {
        if (transaction.Callback?.UsesCallbackId == true)
        {
            transaction.AssignCallbackId(NextCallbackId());
        }

        _inFlight = transaction;
        try
        {
            await WriteUntilAcknowledgedAsync(transaction, stopping).ConfigureAwait(false);
            if (transaction.Response is not { } responseTask)
            {
                return default;
            }

            var response = await WaitOrDefaultAsync(responseTask, _options.ResponseTimeout, stopping).ConfigureAwait(false);
            if (response is null)
            {
                return await HandleMissingResponseAsync(transaction, stopping).ConfigureAwait(false);
            }

            // No callback follows a response that did not accept the request; the caller reads that from the response.
            if (transaction.Callback is not { } callback || !SerialApiCallback.IsAccepted(response.Value))
            {
                return response.Value;
            }

            return await WaitForCallbackAsync(transaction, callback.AbortsSendData ? _options.SendDataAbortTimeout : null, stopping).ConfigureAwait(false)
                ?? throw new ZWaveTimeoutException(
                    $"The Z-Wave controller did not report the result of function 0x{transaction.Function:X2} within {_options.CallbackTimeout.TotalSeconds} s.");
        }
        finally
        {
            _inFlight = null;
        }
    }

    // The controller may still be transmitting, so SendData is aborted and its callback is consumed here: taken by a
    // later request, it would report the wrong transmission. An OK callback still makes it a success, as in zwave-js.
    private async Task<DataFrame> HandleMissingResponseAsync(SerialApiTransaction transaction, CancellationToken stopping)
    {
        if (transaction.Callback is { AbortsSendData: true })
        {
            await AbortSendDataAsync(transaction, stopping).ConfigureAwait(false);
            if (await WaitForCallbackAsync(transaction, abortAfter: null, stopping).ConfigureAwait(false) is { } frame
                && SerialApiCallback.IsTransmitted(frame))
            {
                return frame;
            }
        }

        throw new ZWaveTimeoutException($"The Z-Wave controller did not answer function 0x{transaction.Function:X2}.");
    }

    // Returns null when the callback timed out. With abortAfter, SendDataAbort is written once that time passed or the
    // caller canceled, and the callback is still awaited until the callback timeout.
    private async Task<DataFrame?> WaitForCallbackAsync(SerialApiTransaction transaction, TimeSpan? abortAfter, CancellationToken stopping)
    {
        var callback = transaction.CallbackResult!;
        using var timers = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        try
        {
            var deadline = Task.Delay(_options.CallbackTimeout, _options.TimeProvider, timers.Token);
            if (abortAfter is { } abortTimeout)
            {
                var abort = Task.WhenAny(Task.Delay(abortTimeout, _options.TimeProvider, timers.Token), transaction.CancellationRequested);
                if (await Task.WhenAny(callback, deadline, abort).ConfigureAwait(false) == abort)
                {
                    stopping.ThrowIfCancellationRequested();
                    await AbortSendDataAsync(transaction, stopping).ConfigureAwait(false);
                }
            }

            if (await Task.WhenAny(callback, deadline).ConfigureAwait(false) == callback)
            {
                // Faults with the connection failure when the connection failed meanwhile.
                return await callback.ConfigureAwait(false);
            }

            stopping.ThrowIfCancellationRequested();
            return null;
        }
        finally
        {
            await timers.CancelAsync().ConfigureAwait(false);
        }
    }

    // Written as one more attempt of the transaction in flight, so the controller's ACK is matched to it and not
    // logged as unexpected. Its outcome does not matter: the callback ends the transaction either way.
    private async Task AbortSendDataAsync(SerialApiTransaction transaction, CancellationToken stopping)
    {
        _logger.TryLog(LogLevel.Warning, null, "Aborting SendData with callback ID {CallbackId}.", transaction.CallbackId);
        var acknowledgement = transaction.StartAttempt();
        await WriteAsync(SerialApiCallback.SendDataAbortFrame, stopping).ConfigureAwait(false);
        if (await WaitOrDefaultAsync(acknowledgement, _options.AcknowledgementTimeout, stopping).ConfigureAwait(false) is null)
        {
            transaction.ExpireAttempt();
        }
    }

    private byte NextCallbackId()
    {
        _lastCallbackId = _lastCallbackId == byte.MaxValue ? (byte)1 : (byte)(_lastCallbackId + 1);
        return _lastCallbackId;
    }

    private async Task WriteUntilAcknowledgedAsync(SerialApiTransaction transaction, CancellationToken stopping)
    {
        var attempts = _options.MaximumSendAttempts;
        FrameKind? result = null;
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            var acknowledgement = transaction.StartAttempt();
            await WriteAsync(transaction.Frame, stopping).ConfigureAwait(false);
            result = await WaitOrDefaultAsync(acknowledgement, _options.AcknowledgementTimeout, stopping).ConfigureAwait(false);
            if (result == FrameKind.Ack)
            {
                return;
            }

            if (result is null)
            {
                transaction.ExpireAttempt();
            }

            if (attempt < attempts)
            {
                _logger.TryLog(LogLevel.Debug, null, "Retransmitting function 0x{Function:X2} after {Result}.", transaction.Function, result?.ToString() ?? "a timeout");
                await Task.Delay(TimeSpan.FromMilliseconds(100 + (attempt - 1) * 1000), _options.TimeProvider, stopping).ConfigureAwait(false);

                // The controller executes an acknowledged request, also one acknowledged late, so another write would run it twice.
                if (transaction.WasAcknowledged)
                {
                    _logger.TryLog(LogLevel.Debug, null, "Not retransmitting function 0x{Function:X2}: an earlier attempt was acknowledged late.", transaction.Function);
                    return;
                }
            }
        }

        // An attempt the controller answered after it timed out also counts: such a controller is slow, not gone.
        if (!transaction.WasAnswered)
        {
            // A controller that answers no attempt at all is gone, so its owner must reconnect.
            var failure = new ZWaveConnectionException(
                $"The Z-Wave controller stopped responding: it answered none of the {attempts} attempts of function 0x{transaction.Function:X2}.");
            Fail(failure);
            throw failure;
        }

        throw result is null
            ? new ZWaveTimeoutException($"The Z-Wave controller did not acknowledge function 0x{transaction.Function:X2} after {attempts} attempts.")
            : new ZWaveControllerException($"The Z-Wave controller answered function 0x{transaction.Function:X2} with {result} after {attempts} attempts.");
    }

    private async Task ReadLoopAsync()
    {
        var stopping = _stopping.Token;
        try
        {
            var failure = await ReadUntilFailureAsync(stopping).ConfigureAwait(false);
            if (!stopping.IsCancellationRequested)
            {
                Fail(failure);
            }
        }
        catch (Exception) when (stopping.IsCancellationRequested)
        {
            // Disposed or failed; disposing also closes the stream under a pending read.
        }
    }

    private async Task<ZWaveConnectionException> ReadUntilFailureAsync(CancellationToken stopping)
    {
        try
        {
            while (await _frames.ReadAsync(stopping).ConfigureAwait(false) is { } frame)
            {
                await HandleFrameAsync(frame, stopping).ConfigureAwait(false);
            }

            return new ZWaveConnectionException("The connection to the Z-Wave controller was closed.");
        }
        catch (Exception exception) when (!stopping.IsCancellationRequested)
        {
            return exception as ZWaveConnectionException ?? new ZWaveConnectionException("Reading from the Z-Wave controller failed.", exception);
        }
    }

    private async ValueTask HandleFrameAsync(ParsedFrame frame, CancellationToken stopping)
    {
        switch (frame.Kind)
        {
            case FrameKind.Ack:
            case FrameKind.Nak:
            case FrameKind.Can:
                HandleAcknowledgement(frame.Kind);
                break;

            case FrameKind.ChecksumError:
                _logger.TryLog(LogLevel.Warning, null, "Received a frame with a wrong checksum.");
                await WriteAsync(FrameStream.Nak, stopping).ConfigureAwait(false);
                break;

            case FrameKind.Data:
                await WriteAsync(FrameStream.Ack, stopping).ConfigureAwait(false);
                RouteDataFrame(frame.Data);
                break;
        }
    }

    private void HandleAcknowledgement(FrameKind kind)
    {
        var transaction = _inFlight;
        switch (transaction?.TryAcknowledge(kind) ?? AcknowledgementMatch.None)
        {
            case AcknowledgementMatch.Late:
                _logger.TryLog(LogLevel.Debug, null, "Received a late {Kind} to function 0x{Function:X2} after its attempt timed out.", kind, transaction!.Function);
                break;

            case AcknowledgementMatch.None:
                _logger.TryLog(LogLevel.Debug, null, "Received an unexpected {Kind}.", kind);
                break;
        }
    }

    private void RouteDataFrame(DataFrame data)
    {
        if (data.Type == FrameType.Response)
        {
            if (_inFlight?.TryRespond(data) != true)
            {
                _logger.TryLog(LogLevel.Debug, null, "Received an unexpected response to function 0x{Function:X2}.", data.Function);
            }

            return;
        }

        // An unsolicited frame is delivered before it may complete the callback, so the owner sees a frame that answers
        // the request in flight, such as node information, like any other.
        var isUnsolicited = FunctionId.IsUnsolicited(data.Function);
        if (isUnsolicited)
        {
            _unsolicitedFrames.Writer.TryWrite(data);
        }

        if (_inFlight?.TryCallback(data) != true && !isUnsolicited)
        {
            _logger.TryLog(LogLevel.Debug, null, "Received an unexpected callback of function 0x{Function:X2}.", data.Function);
        }
    }

    private async Task WriteAsync(ReadOnlyMemory<byte> frame, CancellationToken cancellationToken)
    {
        try
        {
            await _frames.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
        }
        catch (ZWaveConnectionException failure)
        {
            Fail(failure);
            throw;
        }
    }

    private async Task<T?> WaitOrDefaultAsync<T>(Task<T> task, TimeSpan timeout, CancellationToken cancellationToken)
        where T : struct
    {
        try
        {
            return await task.WaitAsync(timeout, _options.TimeProvider, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // An answer that completed the task after the timer fired still counts.
            return task.IsCompleted ? await task.ConfigureAwait(false) : null;
        }
    }

    // A new exception per request, as each await that rethrows an exception appends to its stack trace; Completion keeps the
    // shared failure, which every request's exception wraps.
    private Exception CreateStoppedException() =>
        _failure is { } failure ? new ZWaveConnectionException(failure.Message, failure) : new ObjectDisposedException(nameof(SerialApiDriver));

    private void Fail(ZWaveConnectionException failure)
    {
        if (Interlocked.CompareExchange(ref _failure, failure, null) is not null)
        {
            return;
        }

        _transactions.Complete();
        _inFlight?.FailExchange(failure);

        // Wakes the send loop in a retransmission delay, or one that started an attempt after the pending sources were read.
        _stopping.Cancel();
        while (_transactions.TryTakeQueued(out var transaction))
        {
            transaction.Fail(CreateStoppedException());
        }

        _unsolicitedFrames.Writer.TryComplete();
        _completion.TrySetException(failure);

        // The failure is logged, so it is observed here; an owner that awaits Completion still gets it.
        _ = _completion.Task.Exception;

        // Releases the port also when the owner does not dispose; the loops end through the canceled token.
        _ = _streamClosing.Value;

        _logger.TryLog(LogLevel.Warning, failure, "The connection to the Z-Wave controller failed.");
    }

    /// <summary>
    /// Stops the loops, closes the stream and fails the requests that did not complete. Every call returns the same
    /// disposal, which completes once it finished.
    /// </summary>
    public ValueTask DisposeAsync()
    {
        lock (_lifecycleLock)
        {
            if (_disposal is null)
            {
                _disposed = true;
                _disposal = DisposeCoreAsync();
            }

            return new ValueTask(_disposal);
        }
    }

    private async Task DisposeCoreAsync()
    {
        _transactions.Complete();
        await _stopping.CancelAsync().ConfigureAwait(false);

        // A serial read does not always observe cancellation; closing the stream ends it.
        await _streamClosing.Value.ConfigureAwait(false);

        await Task.WhenAll(_readLoop, _sendLoop).ConfigureAwait(false);

        while (_transactions.TryTakeQueued(out var transaction))
        {
            transaction.Fail(new ObjectDisposedException(nameof(SerialApiDriver)));
        }

        _unsolicitedFrames.Writer.TryComplete();
        _completion.TrySetResult();
        _stopping.Dispose();
        _frames.Dispose();
    }

    private async Task CloseStreamAsync()
    {
        try
        {
            await _stream.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            // Closing an unplugged serial port can throw; the loops still end through the canceled token.
            _logger.TryLog(LogLevel.Warning, exception, "Closing the connection to the Z-Wave controller failed.");
        }
    }
}
