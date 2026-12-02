namespace Namotion.ZWave.Network;

/// <summary>Where the scheduler stands with a node's interview in this connection.</summary>
internal enum InterviewProgress
{
    /// <summary>The interview was not scheduled.</summary>
    NotStarted,

    /// <summary>The interview is queued or runs.</summary>
    Scheduled,

    /// <summary>An attempt failed while the node was dead; its interview is scheduled again once it is alive.</summary>
    Dead,

    /// <summary>Every attempt failed, or the interview failed unexpectedly.</summary>
    GaveUp,

    /// <summary>The interview ended complete.</summary>
    Complete
}

/// <summary>Derives a node's public <see cref="ZWaveInterviewOutcome"/> from its state.</summary>
internal static class InterviewOutcomes
{
    /// <summary>
    /// <see cref="ZWaveInterviewOutcome.Complete"/> at the <see cref="ZWaveInterviewStage.Complete"/> stage, also while the
    /// current values are read; otherwise the scheduler's progress, where a scheduled interview of a node that is asleep or
    /// dead waits for the node.
    /// </summary>
    public static ZWaveInterviewOutcome Compute(NodeState state)
    {
        if (state.InterviewStage == ZWaveInterviewStage.Complete)
        {
            return ZWaveInterviewOutcome.Complete;
        }

        return state.InterviewProgress switch
        {
            InterviewProgress.Scheduled when state.Status is ZWaveNodeStatus.Asleep or ZWaveNodeStatus.Dead => ZWaveInterviewOutcome.WaitingForNode,
            InterviewProgress.Scheduled => ZWaveInterviewOutcome.InProgress,
            InterviewProgress.Dead => ZWaveInterviewOutcome.WaitingForNode,
            InterviewProgress.GaveUp => ZWaveInterviewOutcome.GivenUp,
            _ => ZWaveInterviewOutcome.NotStarted
        };
    }

    /// <summary>
    /// On the dispatch loop: derives the node's outcome and stores it; returns the event to raise when it changed, otherwise null.
    /// </summary>
    public static ZWaveInterviewOutcomeChangedEventArgs? Update(ZWaveNode node)
    {
        var state = node.State;
        var outcome = Compute(state);
        if (outcome == state.InterviewOutcome)
        {
            return null;
        }

        node.State = state with { InterviewOutcome = outcome };
        return new ZWaveInterviewOutcomeChangedEventArgs(node, state.InterviewOutcome, outcome);
    }
}
