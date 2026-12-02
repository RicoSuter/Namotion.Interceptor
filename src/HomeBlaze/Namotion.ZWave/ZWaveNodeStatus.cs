namespace Namotion.ZWave;

/// <summary>
/// Whether a node is reachable. <see cref="Alive"/> and <see cref="Dead"/> apply to nodes that cannot sleep,
/// <see cref="Asleep"/> and <see cref="Awake"/> to nodes that can.
/// </summary>
public enum ZWaveNodeStatus
{
    /// <summary>A node that cannot sleep has not communicated since the connection started.</summary>
    Unknown,

    /// <summary>The node communicated, or acknowledged the last command.</summary>
    Alive,

    /// <summary>The node acknowledged none of the attempts of the last command and sent nothing since.</summary>
    Dead,

    /// <summary>A sleeping node is not listening; commands to it wait until it wakes up.</summary>
    Asleep,

    /// <summary>A sleeping node woke up and listens until it is sent back to sleep.</summary>
    Awake
}
