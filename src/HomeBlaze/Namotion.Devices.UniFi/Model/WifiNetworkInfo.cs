namespace Namotion.Devices.UniFi.Model;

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
