using System.Net;
using Namotion.Devices.UniFi.Model;

namespace Namotion.Devices.UniFi.Tests.Testing;

/// <summary>
/// Builders for snapshot records with the values a test does not care about filled in.
/// </summary>
internal static class Snapshots
{
    internal static UniFiSnapshot Create(
        IReadOnlyList<DeviceInfo>? devices = null,
        IReadOnlyList<ClientInfo>? clients = null,
        IReadOnlyList<NetworkInfo>? networks = null,
        IReadOnlyList<WifiNetworkInfo>? wifiNetworks = null,
        int remoteClientCount = 0) =>
        new("10.1.1", devices ?? [], clients ?? [], remoteClientCount, networks ?? [], wifiNetworks ?? []);

    internal static DeviceInfo Device(
        string id,
        string macAddress,
        UniFiDeviceKind? kind = UniFiDeviceKind.AccessPoint,
        string? uplinkDeviceId = null,
        IReadOnlyList<PortInfo>? ports = null,
        IReadOnlyList<RadioInfo>? radios = null) =>
        new(id, macAddress, "10.0.0.2", "Device " + id, "Model", kind, UniFiDeviceState.Online, true, "1.0.0", false, uplinkDeviceId,
            ports ?? [], radios ?? [], TimeSpan.FromHours(1), 5m, 40m, 1000, 2000, null, null);

    internal static PortInfo Port(int index, UniFiPortState? state = UniFiPortState.Up, int? speed = 1000, decimal? poePower = null) =>
        new(index, state, null, speed, 2500, null, null, poePower);

    internal static ClientInfo Client(
        string macAddress,
        string? ipAddress = null,
        UniFiClientConnectionType? type = UniFiClientConnectionType.Wireless,
        string? uplinkDeviceId = null,
        string? wifiNetworkName = null,
        int? signalStrength = null) =>
        new(macAddress, ipAddress, "Client " + macAddress, type, new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), uplinkDeviceId, wifiNetworkName, signalStrength);

    internal static NetworkInfo Network(string id, string? subnet, int? vlanId = null) =>
        new(id, "Network " + id, vlanId, true, false, subnet is null ? null : IPNetwork.Parse(subnet), null, null, null);

    internal static WifiNetworkInfo Wifi(
        string id,
        string networkId,
        bool isEnabled = true,
        IReadOnlyList<string>? presharedKeyNetworkIds = null) =>
        new(id, "Wifi " + id, isEnabled, networkId, "Network " + networkId, null, presharedKeyNetworkIds ?? [], ["5GHz"], UniFiWifiSecurityType.Wpa2Personal);
}
