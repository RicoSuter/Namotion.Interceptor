namespace Namotion.ZWave;

/// <summary>A node was added to the running connection.</summary>
public sealed class ZWaveNodeAddedEventArgs(ZWaveNode node) : EventArgs
{
    /// <summary>The new node, which is already in <see cref="ZWaveController.Nodes"/>.</summary>
    public ZWaveNode Node { get; } = node;
}
