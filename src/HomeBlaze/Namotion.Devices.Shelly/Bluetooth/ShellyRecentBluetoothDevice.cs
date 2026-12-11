namespace Namotion.Devices.Shelly.Bluetooth;

/// <summary>
/// A Bluetooth device that a Shelly device relayed recently.
/// </summary>
/// <param name="MacAddress">The MAC address in upper case with colons.</param>
/// <param name="Name">The last local name it broadcast, such as <c>SBBT-002C</c>, or null.</param>
/// <param name="SignalStrength">The signal strength of its last broadcast in dBm.</param>
/// <param name="IsEncrypted">Whether its last broadcast was encrypted.</param>
/// <param name="HasButton">Whether one of its unencrypted broadcasts since it was first listed had a button object.</param>
/// <param name="LastHeard">When HomeBlaze received its last broadcast.</param>
internal sealed record ShellyRecentBluetoothDevice(
    string MacAddress, string? Name, int SignalStrength, bool IsEncrypted, bool HasButton, DateTimeOffset LastHeard);
