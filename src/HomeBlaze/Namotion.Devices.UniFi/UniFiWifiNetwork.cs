using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Devices;
using Namotion.Devices.UniFi.Model;
using Namotion.Interceptor.Attributes;

namespace Namotion.Devices.UniFi;

/// <summary>
/// A Wi-Fi network (SSID) of the site, keyed by its id. Read only: it is not switched through the console.
/// </summary>
[InterceptorSubject]
public partial class UniFiWifiNetwork : ISwitchState, ITitleProvider, IIconProvider
{
    public UniFiWifiNetwork(string id)
    {
        Id = id;
        Ssid = id;
        IsOn = null;
        NetworkName = null;
        VlanId = null;
        Bands = null;
        SecurityType = null;
    }

    [State(Position = 400)]
    public partial string Id { get; internal set; }

    [State(Position = 401)]
    public partial string Ssid { get; internal set; }

    /// <summary>
    /// Whether the Wi-Fi is enabled.
    /// </summary>
    public partial bool? IsOn { get; internal set; }

    /// <summary>
    /// The name of the network the Wi-Fi joins its clients to, null when the console names none.
    /// </summary>
    [State(Position = 402)]
    public partial string? NetworkName { get; internal set; }

    [State(Position = 403)]
    public partial int? VlanId { get; internal set; }

    /// <summary>
    /// The bands the Wi-Fi is broadcast on, separated by a comma.
    /// </summary>
    [State(Position = 404)]
    public partial string? Bands { get; internal set; }

    [State(Position = 405)]
    public partial UniFiWifiSecurityType? SecurityType { get; internal set; }

    [Derived]
    public string? Title => Ssid;

    public string IconName => "Wifi";

    internal void Update(WifiNetworkInfo info, NetworkInfo? network)
    {
        Id = info.Id;
        Ssid = info.Ssid;
        IsOn = info.IsEnabled;
        NetworkName = network?.Name;
        VlanId = network?.VlanId;
        Bands = info.Bands.Count == 0 ? null : string.Join(", ", info.Bands);
        SecurityType = info.SecurityType;
    }
}
