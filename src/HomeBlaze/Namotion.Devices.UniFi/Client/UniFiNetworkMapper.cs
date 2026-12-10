using System.Net;
using System.Net.Sockets;
using Namotion.Devices.UniFi.Client.Generated.Models;
using Namotion.Devices.UniFi.Model;

namespace Namotion.Devices.UniFi.Client;

internal static class UniFiNetworkMapper
{
    internal static Dictionary<Guid, string> GetZoneNames(IReadOnlyList<FirewallZone> zones)
    {
        var zoneNames = new Dictionary<Guid, string>(zones.Count);
        foreach (var zone in zones)
        {
            if (zone.Id is { } id && zone.Name is not null)
            {
                zoneNames[id] = zone.Name;
            }
        }

        return zoneNames;
    }

    internal static NetworkInfo[] MapNetworks(NetworkOverview[] overviews, NetworkDetails?[] details, Dictionary<Guid, string> zoneNames)
    {
        var networks = new NetworkInfo[overviews.Length];
        for (var index = 0; index < overviews.Length; index++)
        {
            networks[index] = MapNetwork(overviews[index], details[index] as GatewayManagedNetworkDetails, zoneNames);
        }

        return networks;
    }

    private static NetworkInfo MapNetwork(NetworkOverview overview, GatewayManagedNetworkDetails? gateway, Dictionary<Guid, string> zoneNames) => new(
        overview.Id!.Value.ToString(),
        overview.Name ?? string.Empty,
        overview.VlanId,
        overview.Enabled ?? false,
        overview.Default ?? false,
        CreateSubnet(gateway?.Ipv4Configuration),
        gateway?.IsolationEnabled,
        gateway?.InternetAccessEnabled,
        GetZoneName((overview as GatewayManagedNetworkOverview)?.ZoneId ?? gateway?.ZoneId, zoneNames));

    private static string? GetZoneName(Guid? zoneId, Dictionary<Guid, string> zoneNames) =>
        zoneId is { } id && zoneNames.TryGetValue(id, out var name) ? name : null;

    // The console reports the host address, which has host bits set; IPNetwork requires the network address.
    private static IPNetwork? CreateSubnet(GatewayManagedIPv4Configuration? configuration)
    {
        if (configuration?.PrefixLength is not { } prefix || !IPAddress.TryParse(configuration.HostIpAddress, out var address))
        {
            return null;
        }

        var bits = address.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        return prefix < 0 || prefix > bits ? null : MaskHostBits(address, prefix, bits);
    }

    private static IPNetwork? MaskHostBits(IPAddress address, int prefix, int bits)
    {
        Span<byte> bytes = stackalloc byte[bits / 8];
        if (!address.TryWriteBytes(bytes, out _))
        {
            return null;
        }

        for (var index = 0; index < bytes.Length; index++)
        {
            var maskedBits = Math.Clamp(prefix - index * 8, 0, 8);
            bytes[index] &= (byte)(0xFF << (8 - maskedBits));
        }

        return new IPNetwork(new IPAddress(bytes), prefix);
    }

    internal static IReadOnlyList<WifiNetworkInfo> MapWifiNetworks(IReadOnlyList<WifiBroadcastOverview> overviews, NetworkInfo[] networks)
    {
        // What a native network reference resolves to.
        var defaultNetworkId = Array.Find(networks, static network => network.IsDefault)?.Id;
        var result = new List<WifiNetworkInfo>(overviews.Count);
        foreach (var overview in overviews)
        {
            if (overview.Id is { } id)
            {
                var networkId = ResolveNetworkId(overview.Network, defaultNetworkId);
                var network = FindNetwork(networks, networkId);
                result.Add(new WifiNetworkInfo(
                    id.ToString(),
                    overview.Name ?? string.Empty,
                    overview.Enabled ?? false,
                    networkId,
                    network?.Name,
                    network?.VlanId,
                    GetPresharedKeyNetworkIds(overview.SecurityConfiguration, defaultNetworkId),
                    GetBands(overview),
                    MapSecurityType(overview.SecurityConfiguration?.Type)));
            }
        }

        return result;
    }

    private static NetworkInfo? FindNetwork(NetworkInfo[] networks, string? networkId)
    {
        if (networkId is not null)
        {
            foreach (var network in networks)
            {
                if (network.Id == networkId)
                {
                    return network;
                }
            }
        }

        return null;
    }

    private static UniFiWifiSecurityType? MapSecurityType(string? type) => type switch
    {
        "OPEN" => UniFiWifiSecurityType.Open,
        "WPA2_PERSONAL" => UniFiWifiSecurityType.Wpa2Personal,
        "WPA2_ENTERPRISE" => UniFiWifiSecurityType.Wpa2Enterprise,
        "WPA3_PERSONAL" => UniFiWifiSecurityType.Wpa3Personal,
        "WPA3_ENTERPRISE" => UniFiWifiSecurityType.Wpa3Enterprise,
        "WPA2_WPA3_PERSONAL" => UniFiWifiSecurityType.Wpa2Wpa3Personal,
        "WPA2_WPA3_ENTERPRISE" => UniFiWifiSecurityType.Wpa2Wpa3Enterprise,
        _ => null
    };

    // Only the type and the referenced networks of the security configuration are read, never a passphrase.
    private static List<string> GetPresharedKeyNetworkIds(WifiSecurityConfigurationOverview? security, string? defaultNetworkId)
    {
        var networkIds = new List<string>();
        if (security is IntegrationWifiWpa2PersonalSecurityConfigurationOverviewDto { PresharedKeyNetworkIds: { } references })
        {
            foreach (var reference in references)
            {
                if (ResolveNetworkId(reference, defaultNetworkId) is { } networkId)
                {
                    networkIds.Add(networkId);
                }
            }
        }

        return networkIds;
    }

    private static List<string> GetBands(WifiBroadcastOverview overview)
    {
        var bands = new List<string>();
        if (overview is IntegrationStandardWifiBroadcastOverviewDto { BroadcastingFrequenciesGHz: { } frequencies })
        {
            var values = new List<double>(frequencies.Count);
            foreach (var frequency in frequencies)
            {
                if (frequency is { } value)
                {
                    values.Add(value);
                }
            }

            values.Sort();
            foreach (var value in values)
            {
                bands.Add(UniFiDeviceMapper.GetBand(value));
            }
        }

        return bands;
    }

    private static string? ResolveNetworkId(WifiNetworkReference? reference, string? defaultNetworkId) => reference switch
    {
        IntegrationWifiSpecificNetworkDto specific => specific.NetworkId?.ToString(),
        IntegrationWifiNativeNetworkDto => defaultNetworkId,
        _ => null
    };
}
