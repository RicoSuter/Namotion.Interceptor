namespace Namotion.ZWave;

/// <summary>A node's <see cref="ZWaveNode.LinkStatistics"/> changed.</summary>
public sealed class ZWaveLinkStatisticsChangedEventArgs(ZWaveNode node) : EventArgs
{
    /// <summary>The node whose statistics changed; read <see cref="ZWaveNode.LinkStatistics"/> for the current ones.</summary>
    public ZWaveNode Node { get; } = node;
}
