using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Devices.UniFi.Model;
using Namotion.Interceptor.Attributes;

namespace Namotion.Devices.UniFi;

/// <summary>
/// A network (VLAN) of the site, keyed by its id.
/// </summary>
[InterceptorSubject]
public partial class UniFiNetwork : ITitleProvider, IIconProvider
{
    public UniFiNetwork(string id)
    {
        Id = id;
        Name = id;
        VlanId = null;
        IsEnabled = false;
        IsDefault = false;
        Subnet = null;
        IsIsolated = null;
        HasInternetAccess = null;
        FirewallZoneName = null;
        Clients = new Dictionary<string, UniFiClient>(StringComparer.Ordinal);
        WifiNetworks = new Dictionary<string, UniFiWifiNetwork>(StringComparer.Ordinal);
    }

    [State(Position = 400)]
    public partial string Id { get; internal set; }

    [State(Position = 401)]
    public partial string Name { get; internal set; }

    [State(Position = 402)]
    public partial int? VlanId { get; internal set; }

    [State(Position = 403)]
    public partial bool IsEnabled { get; internal set; }

    [State(Position = 404)]
    public partial bool IsDefault { get; internal set; }

    /// <summary>
    /// The subnet in CIDR notation, null when the console reports none.
    /// </summary>
    [State(Position = 405)]
    public partial string? Subnet { get; internal set; }

    [State(Position = 406)]
    public partial bool? IsIsolated { get; internal set; }

    [State(Position = 407)]
    public partial bool? HasInternetAccess { get; internal set; }

    [State(Position = 408)]
    public partial string? FirewallZoneName { get; internal set; }

    /// <summary>
    /// The present clients whose IP address is in the subnet of this network and in no other, the same subjects as in
    /// <see cref="UniFiConsole.Clients"/>.
    /// </summary>
    [State(Position = 420)]
    public partial Dictionary<string, UniFiClient> Clients { get; internal set; }

    /// <summary>
    /// The enabled Wi-Fi networks that serve this network, the same subjects as in <see cref="UniFiConsole.WifiNetworks"/>.
    /// </summary>
    [State(Position = 421)]
    public partial Dictionary<string, UniFiWifiNetwork> WifiNetworks { get; internal set; }

    [Derived]
    [State(Position = 409)]
    public int ClientCount => Clients.Count;

    /// <summary>
    /// The SSIDs of <see cref="WifiNetworks"/>, sorted and separated by a comma, null when there are none.
    /// </summary>
    [Derived]
    [State(Position = 410)]
    public string? WifiNetworkNames
    {
        get
        {
            if (WifiNetworks.Count == 0)
            {
                return null;
            }

            var names = new List<string>(WifiNetworks.Count);
            foreach (var wifiNetwork in WifiNetworks.Values)
            {
                names.Add(wifiNetwork.Ssid);
            }

            names.Sort(StringComparer.Ordinal);
            return string.Join(", ", names);
        }
    }

    [Derived]
    public string? Title => Name;

    public string IconName => "Lan";

    internal void Update(NetworkInfo info)
    {
        Id = info.Id;
        Name = info.Name;
        VlanId = info.VlanId;
        IsEnabled = info.IsEnabled;
        IsDefault = info.IsDefault;
        Subnet = info.Subnet?.ToString();
        IsIsolated = info.IsIsolated;
        HasInternetAccess = info.HasInternetAccess;
        FirewallZoneName = info.FirewallZoneName;
    }
}
