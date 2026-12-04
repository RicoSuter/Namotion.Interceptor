namespace Namotion.ZWave;

/// <summary>A node's <see cref="ZWaveNode.InterviewOutcome"/> changed.</summary>
public sealed class ZWaveInterviewOutcomeChangedEventArgs(ZWaveNode node, ZWaveInterviewOutcome previousOutcome, ZWaveInterviewOutcome outcome) : EventArgs
{
    public ZWaveNode Node { get; } = node;

    public ZWaveInterviewOutcome PreviousOutcome { get; } = previousOutcome;

    public ZWaveInterviewOutcome Outcome { get; } = outcome;
}
