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
