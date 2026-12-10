using Microsoft.Kiota.Abstractions.Serialization;
using Namotion.Devices.UniFi.Client.Generated.Models;
using Namotion.Devices.UniFi.Model;

namespace Namotion.Devices.UniFi.Client;

internal static class UniFiClientMapper
{
    /// <returns>The clients with a MAC address, and the number of the others (for example VPN clients), which cannot be identified by a MAC address.</returns>
    internal static (ClientInfo[] Clients, int RemoteClientCount) Map(IReadOnlyList<ClientOverview> overviews)
    {
        var clients = new List<ClientInfo>(overviews.Count);
        var remote = 0;
        foreach (var overview in overviews)
        {
            var macAddress = NormalizeMacAddress(GetMacAddress(overview));
            if (macAddress is null)
            {
                remote++;
            }
            else
            {
                clients.Add(new ClientInfo(macAddress, overview.IpAddress, overview.Name, MapConnectionType(overview.Type), overview.ConnectedAt, GetUplinkDeviceId(overview)));
            }
        }

        return ([.. clients], remote);
    }

    private static UniFiClientConnectionType? MapConnectionType(string? type) => type switch
    {
        "WIRED" => UniFiClientConnectionType.Wired,
        "WIRELESS" => UniFiClientConnectionType.Wireless,
        "VPN" => UniFiClientConnectionType.Vpn,
        "TELEPORT" => UniFiClientConnectionType.Teleport,
        _ => null
    };

    internal static string? NormalizeMacAddress(string? macAddress) =>
        string.IsNullOrWhiteSpace(macAddress) ? null : macAddress.Trim().Replace('-', ':').ToUpperInvariant();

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
