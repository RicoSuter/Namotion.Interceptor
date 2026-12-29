namespace Namotion.ZWave.Network;

/// <summary>
/// One run of a node's interview, from its scheduling until it ended. A run starts once the node's run before it ended,
/// so that no result of an earlier run is applied after a reinterview discarded the node's facts. The flags are read and
/// written under the scheduler's lock.
/// </summary>
internal sealed class InterviewRun
{
    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource _cancellation;
    private bool _isCancelRequested;

    public InterviewRun(ZWaveNode node, InterviewRun? previous, bool isReinterview, CancellationToken stopping)
    {
        Node = node;
        Previous = previous?.Ended ?? Task.CompletedTask;
        IsReinterview = isReinterview;
        IsFirstOfAddedNode = node.IsAdded && previous is null;
        _cancellation = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        Token = _cancellation.Token;
    }

    public ZWaveNode Node { get; }

    /// <summary>Completes when the node's run before this one ended; never faults.</summary>
    public Task Previous { get; }

    /// <summary>Whether the run is the first one of an added node, which also sets its SUC return route.</summary>
    public bool IsFirstOfAddedNode { get; }

    /// <summary>Whether the run discards the node's interview facts before it interviews it from the start.</summary>
    public bool IsReinterview { get; }

    /// <summary>
    /// What keeps an added node awake from its publication until its first interview attempt does, or null for any other
    /// run. Released by the run.
    /// </summary>
    public NodeKeepAwake? KeepAwake { get; init; }

    /// <summary>Canceled when the scheduler stops or a reinterview replaces the run.</summary>
    public CancellationToken Token { get; }

    /// <summary>Completes when the run ended, however it ended; never faults.</summary>
    public Task Ended => _ended.Task;

    /// <summary>Whether a reinterview run discarded the node's facts; until then, further reinterviews join it.</summary>
    public bool HasBegun { get; set; }

    /// <summary>How the interview of the run ended, or null while it did not end with a result.</summary>
    public InterviewResult? Result { get; set; }

    public bool HasEnded { get; private set; }

    /// <summary>The waits of <see cref="ZWaveNode.ReinterviewAsync"/> that this run serves once it has begun.</summary>
    public List<TaskCompletionSource<ZWaveInterviewOutcome>> Waiters { get; } = [];

    /// <summary>
    /// Under the lock: marks the run as canceled and returns the source to cancel once the lock is released, so that no
    /// continuation runs under the lock; null when the run already ended.
    /// </summary>
    public CancellationTokenSource? RequestCancel()
    {
        if (HasEnded)
        {
            return null;
        }

        _isCancelRequested = true;
        return _cancellation;
    }

    /// <summary>Under the lock: marks the run as ended; call <see cref="CompleteEnded"/> once the lock is released.</summary>
    public void End()
    {
        HasEnded = true;

        // A source whose cancellation was requested may still be canceling outside the lock, so it is left undisposed.
        if (!_isCancelRequested)
        {
            _cancellation.Dispose();
        }
    }

    /// <summary>Completes <see cref="Ended"/>.</summary>
    public void CompleteEnded() => _ended.TrySetResult();
}
