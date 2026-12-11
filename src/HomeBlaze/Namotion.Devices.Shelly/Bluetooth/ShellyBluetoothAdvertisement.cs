namespace Namotion.Devices.Shelly.Bluetooth;

/// <summary>
/// A Bluetooth LE broadcast with BTHome service data that a Shelly device relayed to HomeBlaze.
/// </summary>
// A class rather than a record: record equality would compare ServiceData by reference. Deliberately not an IEvent, so
// that per-broadcast traffic is not offered as an automation event.
public sealed class ShellyBluetoothAdvertisement
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ShellyBluetoothAdvertisement"/> class.
    /// </summary>
    /// <param name="macAddress">The MAC address of the sender: six hex bytes in any case, with colons, hyphens or no separators.</param>
    /// <param name="signalStrength">The signal strength at the gateway in dBm.</param>
    /// <param name="name">The local name of the sender, or null.</param>
    /// <param name="serviceData">The BTHome service data after the service UUID, device information byte first.</param>
    /// <param name="gatewayDevice">The Shelly device that relayed the broadcast.</param>
    /// <param name="receivedAt">When HomeBlaze received the broadcast.</param>
    /// <exception cref="ArgumentException"><paramref name="macAddress"/> is not six hex bytes.</exception>
    public ShellyBluetoothAdvertisement(
        string macAddress, int signalStrength, string? name, ReadOnlyMemory<byte> serviceData, ShellyDevice gatewayDevice, DateTimeOffset receivedAt)
    {
        ArgumentNullException.ThrowIfNull(gatewayDevice);
        if (!ShellyBluetoothAddress.TryNormalize(macAddress, out var normalizedAddress))
            throw new ArgumentException($"'{macAddress}' is not a MAC address of six hex bytes.", nameof(macAddress));

        MacAddress = normalizedAddress;
        SignalStrength = signalStrength;
        Name = name;
        ServiceData = serviceData;
        GatewayDevice = gatewayDevice;
        ReceivedAt = receivedAt;
    }

    /// <summary>Gets the MAC address of the sender in upper case with colons, such as <c>7C:C6:B6:12:34:56</c>.</summary>
    public string MacAddress { get; }

    /// <summary>Gets the signal strength at the gateway in dBm.</summary>
    public int SignalStrength { get; }

    /// <summary>Gets the local name of the sender, such as <c>SBBT-002C</c>, or null when the broadcast has none (a passive scan may not receive it).</summary>
    public string? Name { get; }

    /// <summary>Gets the BTHome service data after the service UUID, device information byte first.</summary>
    public ReadOnlyMemory<byte> ServiceData { get; }

    /// <summary>Gets the Shelly device that relayed the broadcast.</summary>
    public ShellyDevice GatewayDevice { get; }

    /// <summary>Gets when HomeBlaze received the broadcast.</summary>
    public DateTimeOffset ReceivedAt { get; }
}
