namespace Namotion.ZWave.Diagnostics;

/// <summary>
/// Which route of a node a <see cref="ZWaveRoute"/> describes.
/// </summary>
public enum ZWaveRouteKind : byte
{
    /// <summary>The last working route the controller stored.</summary>
    LastWorking = 1,

    /// <summary>The route that worked before the last working route.</summary>
    NextToLastWorking = 2,

    /// <summary>A route an application set for the node.</summary>
    Application = 0x10,

    /// <summary>The route the last transmission to the node took, as its transmit report states.</summary>
    LastTransmission = 0x80
}
