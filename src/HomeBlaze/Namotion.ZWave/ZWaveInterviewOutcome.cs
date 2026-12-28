namespace Namotion.ZWave;

/// <summary>Where a node's interview stands in this connection, see <see cref="ZWaveNode.InterviewOutcome"/>.</summary>
public enum ZWaveInterviewOutcome
{
    /// <summary>
    /// No interview of the node started in this connection: before <see cref="ZWaveController.StartInterview"/>, and for a
    /// node that is not active.
    /// </summary>
    NotStarted,

    /// <summary>
    /// The interview is queued or runs, including the delay before its next attempt. The listening nodes are interviewed
    /// one at a time, so most of them wait for their turn.
    /// </summary>
    InProgress,

    /// <summary>The interview waits until the node is reachable: a sleeping node until it wakes up, a dead node until it is alive.</summary>
    WaitingForNode,

    /// <summary>The interview reached <see cref="ZWaveInterviewStage.Complete"/>; for a node restored as complete from the node cache from the connect on.</summary>
    Complete,

    /// <summary>
    /// Every attempt failed, or the interview failed unexpectedly; the next connection or
    /// <see cref="ZWaveNode.ReinterviewAsync"/> interviews the node again.
    /// </summary>
    GivenUp
}
