using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave;

/// <summary>A node sent a command: a report, a notification, a Get or any other command, decoded and unwrapped.</summary>
public sealed class ZWaveCommandReceivedEventArgs(ZWaveNode node, ZWaveReceivedCommand received) : EventArgs
{
    public ZWaveNode Node { get; } = node;

    /// <summary>
    /// The command with the endpoint it came from and the encapsulations it came through; an <see cref="UnknownCommand"/>
    /// when it was not decoded.
    /// </summary>
    public ZWaveReceivedCommand Received { get; } = received;
}
