using System.Net;

namespace Namotion.Devices.UniFi.Model;

/// <summary>
/// The state of one site at one poll, independent of the generated API types.
/// </summary>
internal sealed record UniFiSnapshot(
    string? ApplicationVersion,
    IReadOnlyList<DeviceInfo> Devices,
    IReadOnlyList<ClientInfo> Clients,
    int RemoteClientCount,
    IReadOnlyList<NetworkInfo> Networks,
    IReadOnlyList<WifiNetworkInfo> WifiNetworks);

// The values from the internal API (Temperature and AvailableFirmwareVersion of a device, PoEPower of a port,
// WifiNetworkName and SignalStrength of a client) are null when its request failed in this poll.

// MacAddress: upper case with colons. Kind: null when this poll cannot tell it, which keeps the kind the device had.
internal sealed record DeviceInfo(
    string Id,
    string MacAddress,
    string? IpAddress,
    string? Name,
    string? Model,
    UniFiDeviceKind? Kind,
    UniFiDeviceState? State,
    bool IsConnected,
    string? FirmwareVersion,
    bool? IsFirmwareUpdatable,
    string? UplinkDeviceId,
    IReadOnlyList<PortInfo> Ports,
    IReadOnlyList<RadioInfo> Radios,
    TimeSpan? Uptime,
    decimal? CpuUtilization,
    decimal? MemoryUtilization,
    decimal? UplinkTransmitRate,
    decimal? UplinkReceiveRate,
    decimal? Temperature,
    string? AvailableFirmwareVersion);

internal sealed record PortInfo(
    int Index,
    UniFiPortState? State,
    UniFiPortConnector? Connector,
    int? Speed,
    int? MaximumSpeed,
    string? PoEStandard,
    UniFiPoEState? PoEState,
    decimal? PoEPower);

// Band: 2.4GHz, 5GHz or 6GHz. Key: unique among the radios of a device; the first radio of a band uses the band, later ones add " 2", " 3".
internal sealed record RadioInfo(string Key, string Band, int? Channel, int? ChannelWidth, string? Standard, decimal? TransmitRetries);

// MacAddress: upper case with colons. WifiNetworkName: the SSID the console reports for the client, never empty.
internal sealed record ClientInfo(
    string MacAddress,
    string? IpAddress,
    string? Name,
    UniFiClientConnectionType? Type,
    DateTimeOffset? ConnectedAt,
    string? UplinkDeviceId,
    string? WifiNetworkName,
    int? SignalStrength);

// Subnet: in network-address form, null when the console reported no address or prefix length.
internal sealed record NetworkInfo(
    string Id,
    string Name,
    int? VlanId,
    bool IsEnabled,
    bool IsDefault,
    IPNetwork? Subnet,
    bool? IsIsolated,
    bool? HasInternetAccess,
    string? FirewallZoneName);

// NetworkId: a native reference is resolved to the id of the default network. NetworkName, VlanId: of the network
// NetworkId names, null when the snapshot has none.
internal sealed record WifiNetworkInfo(
    string Id,
    string Ssid,
    bool IsEnabled,
    string? NetworkId,
    string? NetworkName,
    int? VlanId,
    IReadOnlyList<string> PresharedKeyNetworkIds,
    IReadOnlyList<string> Bands,
    UniFiWifiSecurityType? SecurityType);
