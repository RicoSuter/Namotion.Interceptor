namespace Namotion.Devices.UniFi.Model;

// MacAddress: upper case with colons. WifiNetworkName: the SSID the console reports for the client, never empty.
// WifiNetworkName, SignalStrength: from the internal API, null when its request failed in this poll.
internal sealed record ClientInfo(
    string MacAddress,
    string? IpAddress,
    string? Name,
    UniFiClientConnectionType? Type,
    DateTimeOffset? ConnectedAt,
    string? UplinkDeviceId,
    string? WifiNetworkName,
    int? SignalStrength);
