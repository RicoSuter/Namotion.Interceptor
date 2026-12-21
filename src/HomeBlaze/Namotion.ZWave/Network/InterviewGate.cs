namespace Namotion.ZWave.Network;

/// <summary>
/// Holds back new interview attempts and automatic refreshes: of every node while an operation runs that adds or removes a
/// node, until it publishes an added one, and of every other node while the interview of an added node has priority.
/// Requests that are being sent, user commands and Supervision answers never wait for it. Thread-safe; nothing is called
/// under its lock.
/// </summary>
internal sealed class InterviewGate(ZWaveNetwork network)
{
    private readonly Lock _lock = new();
    private bool _isOperationRunning;
    private ZWaveNode? _priorityNode;

    // Replaced when the gate changes, and completed afterwards, so that the waits check it again.
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Whether a new attempt or refresh of the node may start.</summary>
    public bool IsOpenFor(ZWaveNode node)
    {
        lock (_lock)
        {
            return !_isOperationRunning && (_priorityNode is null || _priorityNode == node);
        }
    }

    /// <summary>Completes once a new attempt or refresh of the node may start; synchronously when it already may.</summary>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public async ValueTask WaitAsync(ZWaveNode node, CancellationToken cancellationToken)
    {
        while (true)
        {
            // Taken before the check, so that a change after it completes the wait.
            Task changed;
            lock (_lock)
            {
                changed = _changed.Task;
            }

            if (IsOpenFor(node))
            {
                return;
            }

            await changed.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>An operation starts: every node waits, also one that was added before and keeps its priority.</summary>
    public void BeginOperation() => Change(() => _isOperationRunning = true);

    public void EndOperation() => Change(() => _isOperationRunning = false);

    /// <summary>
    /// The running operation published the node, which is its last change: the interview of the node starts at once, and
    /// the other ones wait until it is complete, waits for the node, gave up, or
    /// <see cref="NetworkOperationLimits.InterviewPriority"/> passed.
    /// </summary>
    public void BeginPriority(ZWaveNode node)
    {
        Change(() =>
        {
            _isOperationRunning = false;
            _priorityNode = node;
        });
        _ = EndPriorityAfterLimitAsync(node);
    }

    /// <summary>On the dispatch loop: the interview of a node reached an outcome, which ends its priority unless it goes on.</summary>
    public void OnInterviewOutcomeChanged(ZWaveNode node, ZWaveInterviewOutcome outcome)
    {
        if (outcome is ZWaveInterviewOutcome.Complete or ZWaveInterviewOutcome.WaitingForNode or ZWaveInterviewOutcome.GivenUp)
        {
            EndPriority(node);
        }
    }

    private void EndPriority(ZWaveNode node) => Change(() => _priorityNode = _priorityNode == node ? null : _priorityNode);

    private void Change(Action change)
    {
        TaskCompletionSource changed;
        lock (_lock)
        {
            change();
            changed = _changed;
            _changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        changed.SetResult();
    }

    // Never faults.
    private async Task EndPriorityAfterLimitAsync(ZWaveNode node)
    {
        await Task.Delay(NetworkOperationLimits.InterviewPriority, network.Options.TimeProvider, network.Stopping)
            .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        EndPriority(node);
    }
}
