using System.Net;

namespace Namotion.Devices.UniFi.Model;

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
