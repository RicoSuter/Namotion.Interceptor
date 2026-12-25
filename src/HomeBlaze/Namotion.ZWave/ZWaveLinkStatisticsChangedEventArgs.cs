namespace Namotion.ZWave;

/// <summary>A node's <see cref="ZWaveNode.LinkStatistics"/> changed.</summary>
public sealed class ZWaveLinkStatisticsChangedEventArgs(ZWaveNode node) : EventArgs
{
    public ZWaveNode Node { get; } = node;
}
