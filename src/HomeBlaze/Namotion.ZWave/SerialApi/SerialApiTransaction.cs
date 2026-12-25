namespace Namotion.ZWave.SerialApi;

/// <summary>
/// A request queued in the driver. Canceling its token completes it at once; the driver skips it when it is still queued.
/// While it is in flight, the send loop starts its attempts and the read loop completes their acknowledgement, the response
/// and the callback.
/// </summary>
internal sealed class SerialApiTransaction
{
    private static readonly Task NeverCompleted = new TaskCompletionSource().Task;

    private readonly TaskCompletionSource<DataFrame> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<DataFrame> _response = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<DataFrame>? _callback;
    private readonly TaskCompletionSource? _cancellationRequested;
    private readonly CancellationTokenRegistration _cancellationRegistration;
    private volatile Attempt? _acknowledgement;

    // Set by the read loop when any attempt got an ACK, NAK or CAN, also one that came after its attempt timed out.
    private volatile bool _answered;

    // Written only by the read loop, which handles the ACK, the response and the callback in their order on the line; the
    // send loop reads it after a retransmission delay.
    private volatile bool _acknowledged;

    // Set by the read loop for a request that its ACK completes, which has no callback to wait for, see HasOwnCallback.
    private volatile bool _hasOwnCallback;

    // Read and written only by the send loop.
    private bool _wasRepeatedAfterTimeout;

    /// <exception cref="ArgumentOutOfRangeException">The payload, with the callback ID if the request has one, does not fit into a frame.</exception>
    public SerialApiTransaction(byte function, ReadOnlyMemory<byte> payload, SerialApiCallback? callback, CancellationToken cancellationToken)
    {
        Function = function;
        Callback = callback;

        // Encoded here, so that a payload that does not fit fails the caller before anything is queued.
        Frame = FrameEncoder.Encode(FrameType.Request, function, payload.Span, reservedBytes: callback?.UsesCallbackId == true ? 1 : 0);

        if (callback is not null)
        {
            _callback = new TaskCompletionSource<DataFrame>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (callback.AbortsSendData && cancellationToken.CanBeCanceled)
            {
                _cancellationRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }

        if (cancellationToken.CanBeCanceled)
        {
            _cancellationRegistration = cancellationToken.Register(
                static (state, token) =>
                {
                    var transaction = (SerialApiTransaction)state!;
                    transaction._result.TrySetCanceled(token);
                    transaction._cancellationRequested?.TrySetResult();
                },
                this);
        }
    }

    public byte Function { get; }

    /// <summary>
    /// Whether the send loop takes the transaction before the queued ones that are not immediate, such as a reply a device
    /// waits for; the transaction in flight is never preempted.
    /// </summary>
    public bool IsImmediate { get; init; }

    /// <summary>
    /// Whether the send loop takes the transaction only when no other one is queued, and waits only
    /// <see cref="SerialApiDriver.DiagnosticResponseTimeout"/> for its response.
    /// </summary>
    public bool IsDiagnostic { get; init; }

    /// <summary>Whether the request has no response, so that its ACK completes it.</summary>
    public bool IsCompletedByAcknowledgement { get; init; }

    /// <summary>
    /// Decides whether the request is written and reports whether it was accepted, or null for a request that only its
    /// token cancels.
    /// </summary>
    public RequestClaim? Claim { get; init; }

    /// <summary>
    /// The encoded request frame. For a request with a callback ID, it holds the ID once <see cref="AssignCallbackId"/> ran.
    /// </summary>
    public byte[] Frame { get; }

    /// <summary>
    /// The callback the request expects after its response, or <c>null</c> for a request without one.
    /// </summary>
    public SerialApiCallback? Callback { get; }

    /// <summary>
    /// The callback ID of the request, 0 when it has none. Set by the send loop before the first write.
    /// </summary>
    public byte CallbackId { get; private set; }

    /// <summary>
    /// The callback frame, or <c>null</c> for a request without a callback.
    /// </summary>
    public Task<DataFrame>? CallbackResult => _callback?.Task;

    /// <summary>
    /// Completes when the caller cancels a request whose callback aborts SendData; never completes otherwise.
    /// </summary>
    public Task CancellationRequested => _cancellationRequested?.Task ?? NeverCompleted;

    /// <summary>
    /// The caller's result.
    /// </summary>
    public Task<DataFrame> Task => _result.Task;

    public bool IsCompleted => _result.Task.IsCompleted;

    /// <summary>
    /// The controller's response frame.
    /// </summary>
    public Task<DataFrame> Response => _response.Task;

    /// <summary>
    /// Whether the controller answered any attempt with an ACK, NAK or CAN, also after the attempt timed out.
    /// </summary>
    public bool WasAnswered => _answered;

    /// <summary>
    /// Whether the request's own callback arrived. It proves that the controller got the request, also when its ACK is lost.
    /// </summary>
    public bool HasOwnCallback => _hasOwnCallback || _callback?.Task.IsCompletedSuccessfully == true;

    /// <summary>
    /// Whether the controller got any attempt: it acknowledged one, also after the attempt timed out, or
    /// <see cref="HasOwnCallback"/>. The limit: a NAK or CAN that comes after its attempt timed out can complete the next
    /// attempt before that one's own ACK; an ACK that then arrives during the retransmission delay is not recorded, so the
    /// frame is written again.
    /// </summary>
    public bool WasReceived => _acknowledged || HasOwnCallback;

    /// <summary>
    /// Whether the response refuses a request whose callback <see cref="SerialApiCallback.IsAwaitedWithoutResponse"/>, but
    /// maybe only its repetition: an earlier write timed out, so the controller may have executed that one. It did not take
    /// a write it answered with a NAK or CAN. Called by the send loop.
    /// </summary>
    public bool MayRefuseOnlyRepetition(DataFrame response) =>
        _wasRepeatedAfterTimeout && Callback is { IsAwaitedWithoutResponse: true } callback && !callback.IsAccepted(response);

    public void Complete(DataFrame response)
    {
        _result.TrySetResult(response);
        _cancellationRegistration.Dispose();
    }

    public void Fail(Exception exception)
    {
        _result.TrySetException(exception);
        _cancellationRegistration.Dispose();
    }

    /// <summary>
    /// Starts a write attempt; the returned task completes with the ACK, NAK or CAN that answers it.
    /// Called by the send loop before it writes the frame.
    /// </summary>
    public Task<FrameKind> StartAttempt()
    {
        _wasRepeatedAfterTimeout |= _acknowledgement is { IsExpired: true };
        var acknowledgement = new Attempt();
        _acknowledgement = acknowledgement;
        return acknowledgement.Task;
    }

    /// <summary>
    /// Marks the current attempt as timed out, so that an acknowledgement that still answers it is reported as late.
    /// Called by the send loop.
    /// </summary>
    public void ExpireAttempt()
    {
        if (_acknowledgement is { } acknowledgement)
        {
            acknowledgement.IsExpired = true;
        }
    }

    /// <summary>
    /// Completes the current attempt with an ACK, NAK or CAN; an ACK lets the response be accepted. Called by the read loop.
    /// </summary>
    public AcknowledgementMatch TryAcknowledge(FrameKind kind)
    {
        var acknowledgement = _acknowledgement;
        if (acknowledgement?.TrySetResult(kind) != true)
        {
            return AcknowledgementMatch.None;
        }

        _answered = true;
        if (kind == FrameKind.Ack)
        {
            _acknowledged = true;
        }

        return acknowledgement.IsExpired ? AcknowledgementMatch.Late : AcknowledgementMatch.Current;
    }

    /// <summary>
    /// Completes the response when it answers this request's function and follows its ACK. The controller always
    /// acknowledges before it responds, so a response read before the ACK is stale. Called by the read loop.
    /// </summary>
    public bool TryRespond(DataFrame response) =>
        _acknowledged && response.Function == Function && _response.TrySetResult(response);

    /// <summary>
    /// Assigns the callback ID and writes it into the frame as the last payload byte. Called by the send loop before the
    /// first write.
    /// </summary>
    public void AssignCallbackId(byte callbackId)
    {
        CallbackId = callbackId;
        Frame[^2] = callbackId;
        Frame[^1] = FrameEncoder.ComputeChecksum(Frame.AsSpan(1, Frame.Length - 2));
    }

    /// <summary>
    /// Completes the callback when it matches this request and follows its ACK, or also without an ACK when the callback
    /// <see cref="SerialApiCallback.IsAwaitedWithoutResponse"/>. Called by the read loop.
    /// </summary>
    public bool TryCallback(DataFrame frame) =>
        AcceptsCallback && Callback is { } callback && callback.Matches(frame, CallbackId) && _callback!.TrySetResult(frame);

    /// <summary>
    /// For a request that its ACK completes: sets <see cref="HasOwnCallback"/> when the frame is its callback, whose first
    /// byte is the request's last payload byte; 0 asks for no callback. Called by the read loop.
    /// </summary>
    public void DetectOwnCallback(DataFrame frame)
    {
        if (IsCompletedByAcknowledgement && frame.Function == Function && frame.Payload is [not 0 and var callbackId, ..] && callbackId == Frame[^2])
        {
            _hasOwnCallback = true;
        }
    }

    /// <summary>
    /// Ends the current attempt, the response wait and the callback wait with an exception. The send loop may await none
    /// of them, such as an attempt that already timed out, so the exception is marked as observed.
    /// </summary>
    public void FailExchange(Exception exception)
    {
        FailObserved(_acknowledgement, exception);
        FailObserved(_response, exception);
        FailObserved(_callback, exception);
    }

    private bool AcceptsCallback => _acknowledged || Callback is { IsAwaitedWithoutResponse: true };

    private static void FailObserved<T>(TaskCompletionSource<T>? source, Exception exception)
    {
        if (source?.TrySetException(exception) == true)
        {
            _ = source.Task.Exception;
        }
    }

    private sealed class Attempt() : TaskCompletionSource<FrameKind>(TaskCreationOptions.RunContinuationsAsynchronously)
    {
        public volatile bool IsExpired;
    }
}

/// <summary>
/// Which attempt an ACK, NAK or CAN answered.
/// </summary>
internal enum AcknowledgementMatch
{
    /// <summary>No attempt was waiting for it.</summary>
    None,

    /// <summary>The attempt the send loop is waiting for.</summary>
    Current,

    /// <summary>An attempt that already timed out.</summary>
    Late
}
