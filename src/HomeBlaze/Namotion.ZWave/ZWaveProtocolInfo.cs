namespace Namotion.ZWave;

/// <summary>
/// What the controller knows about a node without asking it: its listening mode, protocol and device classes.
/// </summary>
/// <param name="IsListening">Whether the node's receiver is always on.</param>
/// <param name="IsFrequentListening">Whether the node wakes up every 250 or 1000 ms to listen for a beam (FLiRS).</param>
/// <param name="IsRouting">Whether the node routes frames for other nodes.</param>
/// <param name="ProtocolVersion">The Z-Wave protocol version (1 to 7).</param>
/// <param name="SupportsSecurity">Whether the node supports security.</param>
/// <param name="SupportsBeaming">Whether the node can wake up frequently listening nodes with a beam.</param>
/// <param name="IsController">Whether the node is a controller.</param>
/// <param name="BasicDeviceClass">The basic device class.</param>
/// <param name="GenericDeviceClass">The generic device class.</param>
/// <param name="SpecificDeviceClass">The specific device class, 0 when the node has none.</param>
public sealed record ZWaveProtocolInfo(
    bool IsListening,
    bool IsFrequentListening,
    bool IsRouting,
    byte ProtocolVersion,
    bool SupportsSecurity,
    bool SupportsBeaming,
    bool IsController,
    byte BasicDeviceClass,
    byte GenericDeviceClass,
    byte SpecificDeviceClass)
{
    /// <summary>Gets whether the node can sleep: it is neither listening nor frequently listening.</summary>
    public bool CanSleep => !IsListening && !IsFrequentListening;
}
