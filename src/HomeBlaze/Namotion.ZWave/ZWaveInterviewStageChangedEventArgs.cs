namespace Namotion.ZWave;

/// <summary>A node completed a stage of its interview.</summary>
public sealed class ZWaveInterviewStageChangedEventArgs(ZWaveNode node, ZWaveInterviewStage stage) : EventArgs
{
    public ZWaveNode Node { get; } = node;

    /// <summary>The stage the node completed, now its <see cref="ZWaveNode.InterviewStage"/>.</summary>
    public ZWaveInterviewStage Stage { get; } = stage;
}
