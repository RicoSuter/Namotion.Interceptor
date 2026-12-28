using HomeBlaze.Abstractions.Networking;
using Microsoft.Kiota.Abstractions.Serialization;
using Namotion.Devices.UniFi.Client.Generated.Models;
using Namotion.Devices.UniFi.Client.Internal;
using Namotion.Devices.UniFi.Model;

namespace Namotion.Devices.UniFi.Client.Mapping;

internal static class UniFiClientMapper
{
    /// <param name="overviews">The clients of the official API.</param>
    /// <param name="internalClients">The clients of the internal API, null when its request failed.</param>
    /// <returns>The clients with a MAC address, and the number of the others (for example VPN clients), which cannot be identified by a MAC address.</returns>
    internal static (IReadOnlyList<ClientInfo> Clients, int RemoteClientCount) Map(IReadOnlyList<ClientOverview> overviews, UniFiInternalClient?[]? internalClients)
    {
        var internalByMacAddress = UniFiInternalMapper.IndexByMacAddress(internalClients, static client => client.MacAddress);
        var clients = new List<ClientInfo>(overviews.Count);
        var remote = 0;
        foreach (var overview in overviews)
        {
            var macAddress = MacAddresses.Normalize(GetMacAddress(overview));
            if (macAddress is null)
            {
                remote++;
            }
            else
            {
                var internalClient = internalByMacAddress?.GetValueOrDefault(macAddress);
                clients.Add(new ClientInfo(
                    macAddress,
                    overview.IpAddress,
                    overview.Name,
                    MapConnectionType(overview.Type),
                    overview.ConnectedAt,
                    GetUplinkDeviceId(overview),
                    string.IsNullOrEmpty(internalClient?.Ssid) ? null : internalClient.Ssid,
                    internalClient?.Signal));
            }
        }

        return (clients, remote);
    }

    private static UniFiClientConnectionType? MapConnectionType(string? type) => type switch
    {
        "WIRED" => UniFiClientConnectionType.Wired,
        "WIRELESS" => UniFiClientConnectionType.Wireless,
        "VPN" => UniFiClientConnectionType.Vpn,
        "TELEPORT" => UniFiClientConnectionType.Teleport,
        _ => null
    };

    private static string? GetUplinkDeviceId(ClientOverview overview) => overview switch
    {
        WiredClientOverview wired => wired.UplinkDeviceId?.ToString(),
        WirelessClientOverview wireless => wireless.UplinkDeviceId?.ToString(),
        _ => null
    };

    // A client of a type this version does not know still carries its MAC address in the additional data.
    private static string? GetMacAddress(ClientOverview overview) => overview switch
    {
        WiredClientOverview wired => wired.MacAddress,
        WirelessClientOverview wireless => wireless.MacAddress,
        _ => overview.AdditionalData.TryGetValue("macAddress", out var value) ? AsString(value) : null
    };

    private static string? AsString(object value) => value switch
    {
        string text => text,
        UntypedString untyped => untyped.GetValue(),
        _ => null
    };
}
