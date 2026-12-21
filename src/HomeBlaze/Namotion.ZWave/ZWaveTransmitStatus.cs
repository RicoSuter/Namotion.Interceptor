namespace Namotion.ZWave;

/// <summary>
/// The result of a transmission to a node, as the controller reports it in the callback of SendData.
/// </summary>
public enum ZWaveTransmitStatus : byte
{
    /// <summary>The node acknowledged the frame.</summary>
    Ok = 0x00,

    /// <summary>The node did not acknowledge the frame: it is asleep, dead or out of range.</summary>
    NoAck = 0x01,

    /// <summary>The transmission failed, for example because the radio channel was busy (jammed).</summary>
    Fail = 0x02,

    /// <summary>The controller was not idle.</summary>
    NotIdle = 0x03,

    /// <summary>The controller found no route to the node.</summary>
    NoRoute = 0x04
}
