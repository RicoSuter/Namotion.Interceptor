namespace Namotion.ZWave;

/// <summary>A node's status changed.</summary>
public sealed class ZWaveNodeStatusChangedEventArgs(ZWaveNode node, ZWaveNodeStatus previousStatus, ZWaveNodeStatus status) : EventArgs
{
    public ZWaveNode Node { get; } = node;

    public ZWaveNodeStatus PreviousStatus { get; } = previousStatus;

    public ZWaveNodeStatus Status { get; } = status;
}
