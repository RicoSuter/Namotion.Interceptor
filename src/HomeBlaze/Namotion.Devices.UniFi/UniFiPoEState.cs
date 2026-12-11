namespace Namotion.Devices.UniFi;

/// <summary>
/// The Power over Ethernet state of a port.
/// </summary>
public enum UniFiPoEState
{
    Up,
    Down,

    /// <summary>The port delivers less power than the connected device requests.</summary>
    Limited
}
