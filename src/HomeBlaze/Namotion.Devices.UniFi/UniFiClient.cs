using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Networking;
using HomeBlaze.Abstractions.Sensors;
using Namotion.Devices.Networking;
using Namotion.Devices.UniFi.Model;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;

namespace Namotion.Devices.UniFi;

/// <summary>
/// A device the console lists as a client, such as a computer or a phone, keyed by its MAC address. It stays after the
/// console stops listing it, as absent.
/// </summary>
[InterceptorSubject]
public partial class UniFiClient : IPresenceSensor, INetworkClient, ITitleProvider, IIconProvider
{
    private readonly bool _isPrivateMacAddress;

    public UniFiClient(string macAddress)
    {
        MacAddress = macAddress;
        _isPrivateMacAddress = MacAddresses.IsLocallyAdministered(macAddress);
        Name = null;
        IsPresent = null;
        IpAddress = null;
        IsWireless = null;
        ConnectionType = null;
        ConnectedSince = null;
        LastSeen = null;
        UplinkDeviceName = null;
        UplinkDeviceMacAddress = null;
        NetworkName = null;
        VlanId = null;
        WifiNetworkName = null;
        SignalStrength = null;
        DevicePath = null;
    }

    [State(Position = 400)]
    public partial string? Name { get; internal set; }

    /// <summary>
    /// Whether the console lists the client.
    /// </summary>
    public partial bool? IsPresent { get; internal set; }

    public partial string? IpAddress { get; internal set; }

    public partial string MacAddress { get; internal set; }

    /// <summary>
    /// True for a wireless client and false for a wired one; null for another connection type, such as VPN, or none.
    /// </summary>
    public partial bool? IsWireless { get; internal set; }

    /// <summary>
    /// The connection type; null when the console reports none or one this version does not know.
    /// </summary>
    [State(Position = 401)]
    [Category("Network")]
    public partial UniFiClientConnectionType? ConnectionType { get; internal set; }

    [State(Position = 402)]
    [Category("Network")]
    public partial DateTimeOffset? ConnectedSince { get; internal set; }

    /// <summary>
    /// The time of the last poll that listed the client.
    /// </summary>
    [State(Position = 403)]
    [Category("Network")]
    public partial DateTimeOffset? LastSeen { get; internal set; }

    [State(Position = 404)]
    [Category("Network")]
    public partial string? UplinkDeviceName { get; internal set; }

    [State(Position = 405)]
    [Category("Network")]
    public partial string? UplinkDeviceMacAddress { get; internal set; }

    /// <summary>
    /// The network whose subnet contains the IP address, null when none or several do.
    /// </summary>
    [State(Position = 406)]
    [Category("Network")]
    public partial string? NetworkName { get; internal set; }

    [State(Position = 407)]
    [Category("Network")]
    public partial int? VlanId { get; internal set; }

    /// <summary>
    /// The name of the Wi-Fi of a wireless client: the one the internal API reports, otherwise the only enabled Wi-Fi
    /// that serves the network of the client; null when neither tells it.
    /// </summary>
    [State(Position = 408)]
    [Category("Network")]
    public partial string? WifiNetworkName { get; internal set; }

    /// <summary>
    /// The signal strength of a wireless client, in dBm, from the internal API; null for another client, while it is
    /// absent or when the internal API does not tell it.
    /// </summary>
    [State(Position = 411, Unit = StateUnit.DecibelMilliwatt)]
    [Category("Network")]
    public partial int? SignalStrength { get; internal set; }

    /// <summary>
    /// The canonical path of the subject of this device, null when no subject matches it unambiguously.
    /// </summary>
    [State("Device", Position = 409)]
    [Category("Network")]
    [SubjectPath(typeof(IInterceptorSubject))]
    public partial string? DevicePath { get; internal set; }

    /// <summary>
    /// Whether <see cref="MacAddress"/> is locally administered: a private address, which a phone or computer may
    /// replace with a new one, or the address of a virtual adapter.
    /// </summary>
    [Derived]
    [State(Position = 410)]
    [Category("Network")]
    public bool IsPrivateMacAddress => _isPrivateMacAddress;

    [Derived]
    public string? Title => Name ?? IpAddress ?? MacAddress;

    [Derived]
    public string IconName => IsWireless == true ? "Wifi" : "SettingsEthernet";

    [Derived]
    public string? IconColor => IsPresent == true ? "Success" : null;

    /// <summary>
    /// The API id of the uplink device, null while the client is absent.
    /// </summary>
    internal string? UplinkApiId { get; private set; }

    /// <summary>
    /// The id of the network of the client, null while it is absent or no network is known.
    /// </summary>
    internal string? NetworkId { get; private set; }

    internal void Update(ClientInfo info, DateTimeOffset now, UniFiDevice? uplink, NetworkInfo? network, string? wifiNetworkName)
    {
        Name = info.Name;
        IsPresent = true;
        IpAddress = info.IpAddress;
        IsWireless = IsWirelessType(info.Type);
        ConnectionType = info.Type;
        ConnectedSince = info.ConnectedAt;
        LastSeen = now;
        UplinkApiId = info.UplinkDeviceId;
        UplinkDeviceName = uplink?.Title;
        UplinkDeviceMacAddress = uplink?.MacAddress;
        NetworkId = network?.Id;
        NetworkName = network?.Name;
        VlanId = network?.VlanId;
        WifiNetworkName = IsWireless == true ? wifiNetworkName : null;
        SignalStrength = IsWireless == true ? info.SignalStrength : null;
    }

    private static bool? IsWirelessType(UniFiClientConnectionType? type) => type switch
    {
        UniFiClientConnectionType.Wireless => true,
        UniFiClientConnectionType.Wired => false,
        _ => null
    };

    /// <summary>
    /// Marks the client as no longer listed. It keeps its last name, IP address and time last seen.
    /// </summary>
    internal void Depart()
    {
        IsPresent = false;
        ConnectedSince = null;
        UplinkApiId = null;
        UplinkDeviceName = null;
        UplinkDeviceMacAddress = null;
        NetworkId = null;
        NetworkName = null;
        VlanId = null;
        WifiNetworkName = null;
        SignalStrength = null;
    }
}
