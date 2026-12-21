namespace Namotion.ZWave;

/// <summary>A node completed a stage of its interview, or a reinterview lowered its stage to <see cref="ZWaveInterviewStage.ProtocolInfo"/>.</summary>
public sealed class ZWaveInterviewStageChangedEventArgs(ZWaveNode node, ZWaveInterviewStage stage) : EventArgs
{
    public ZWaveNode Node { get; } = node;

    /// <summary>The node's <see cref="ZWaveNode.InterviewStage"/>: the stage it completed, or <see cref="ZWaveInterviewStage.ProtocolInfo"/> at a reinterview.</summary>
    public ZWaveInterviewStage Stage { get; } = stage;
}
