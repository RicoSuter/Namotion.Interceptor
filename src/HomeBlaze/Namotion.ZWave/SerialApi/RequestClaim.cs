namespace Namotion.ZWave.SerialApi;

/// <summary>
/// Decides between the driver and the owner of a request whether it is written, so that the owner knows for sure: either
/// the owner cancels it while it is queued and it is never written, or the driver takes it out of its queue and it may
/// have been written, whatever happens afterwards. Thread-safe.
/// </summary>
internal sealed class RequestClaim
{
    private const int Queued = 0;
    private const int Taken = 1;
    private const int Canceled = 2;

    private readonly TaskCompletionSource<bool> _accepted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _state;
    private long _takenAt;

    /// <summary>Whether the driver took the request, so that it may have been written.</summary>
    public bool IsTaken => Volatile.Read(ref _state) == Taken;

    /// <summary>The timestamp at which the driver took the request, or null before. Repeated writes don't change it.</summary>
    public long? TakenAt => IsTaken ? _takenAt : null;

    /// <summary>
    /// For a request with a callback: completes with true once the response accepted it, and with false once the ACK or the
    /// response is missing while the callback is still awaited. Never completes when the request ended before.
    /// </summary>
    public Task<bool> Accepted => _accepted.Task;

    /// <summary>
    /// On the send loop, once, before the first write: takes the request at the given timestamp; returns false when its
    /// owner canceled it.
    /// </summary>
    public bool TryTake(long timestamp)
    {
        // Before the state, so that it is set once IsTaken says so.
        _takenAt = timestamp;
        return Interlocked.CompareExchange(ref _state, Taken, Queued) == Queued;
    }

    /// <summary>Returns whether the request is canceled and never written; false when the driver took it before.</summary>
    public bool TryCancel() => Interlocked.CompareExchange(ref _state, Canceled, Queued) != Taken;

    /// <summary>On the send loop: completes <see cref="Accepted"/>.</summary>
    public void SetAccepted(bool isAccepted) => _accepted.TrySetResult(isAccepted);
}
