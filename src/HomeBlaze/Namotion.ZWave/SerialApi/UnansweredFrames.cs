namespace Namotion.ZWave.SerialApi;

/// <summary>
/// Counts the data frames that the controller has not answered. It answers each of them with an ACK, NAK or CAN, which
/// doesn't say which frame it belongs to, and nothing else the host writes. The send loop adds the frames and waits, and the
/// read loop takes the answers.
/// </summary>
internal sealed class UnansweredFrames
{
    private readonly Lock _lock = new();
    private int _count;
    private TaskCompletionSource? _allAnswered;

    /// <summary>Counts a frame, before it is written.</summary>
    public void Add()
    {
        lock (_lock)
        {
            _count++;
        }
    }

    /// <summary>Takes an answer; ignored when no frame waits for one, so that it never counts for a later frame.</summary>
    public void TakeAnswer()
    {
        lock (_lock)
        {
            if (_count > 0 && --_count == 0)
            {
                _allAnswered?.TrySetResult();
            }
        }
    }

    /// <summary>
    /// Waits until every frame was answered, for at most the timeout, and then expects no more answers to them. Ends at
    /// once, without an exception, when the token is canceled.
    /// </summary>
    public async Task WaitAsync(TimeSpan timeout, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        TaskCompletionSource allAnswered;
        lock (_lock)
        {
            if (_count == 0)
            {
                return;
            }

            allAnswered = _allAnswered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        await allAnswered.Task.WaitAsync(timeout, timeProvider, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        lock (_lock)
        {
            _count = 0;
        }
    }
}
