using System.Diagnostics.CodeAnalysis;
using System.Net.NetworkInformation;

namespace Namotion.Devices.Networking;

/// <summary>
/// Helpers for MAC addresses in the notations routers and devices report them.
/// </summary>
public static class MacAddresses
{
    private const int ByteCount = 6;

    /// <returns>The address trimmed, with colons as separators and in upper case, or null when it is empty.</returns>
    public static string? Normalize(string? macAddress) =>
        string.IsNullOrWhiteSpace(macAddress) ? null : macAddress.Trim().Replace('-', ':').ToUpperInvariant();

    /// <returns>
    /// Whether the address is locally administered rather than assigned by the manufacturer, as a private (randomized)
    /// address and the address of a virtual adapter are; false when it is not a MAC address.
    /// </returns>
    public static bool IsLocallyAdministered(string? macAddress) =>
        TryParse(macAddress, out var address) && (address.GetAddressBytes()[0] & 0b10) != 0;

    /// <summary>
    /// Parses a six byte address in any notation (<c>AA:BB:…</c>, <c>aa-bb-…</c>, <c>aabb.ccdd.eeff</c>,
    /// <c>AABB…</c>), ignoring surrounding white space.
    /// </summary>
    internal static bool TryParse(string? macAddress, [NotNullWhen(true)] out PhysicalAddress? address)
    {
        if (string.IsNullOrWhiteSpace(macAddress) ||
            !PhysicalAddress.TryParse(macAddress.AsSpan().Trim(), out address) ||
            address.GetAddressBytes().Length != ByteCount)
        {
            address = null;
            return false;
        }

        return true;
    }
}
