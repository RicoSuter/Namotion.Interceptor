namespace Namotion.Matter.Commissioning;

/// <summary>How a device can be found for commissioning.</summary>
[Flags]
public enum MatterDiscoveryCapabilities
{
    /// <summary>No capability stated.</summary>
    None = 0,

    /// <summary>Over a Wi-Fi soft access point.</summary>
    SoftAccessPoint = 1,

    /// <summary>Over Bluetooth Low Energy.</summary>
    Bluetooth = 2,

    /// <summary>On the IP network the controller is on.</summary>
    OnNetwork = 4
}
