using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;

namespace Namotion.Devices.Networking;

internal static class HostAddresses
{
    /// <returns>
    /// The IP address in its canonical form, without brackets and port and with an IPv4 address mapped to IPv6
    /// as IPv4, or null when it is none.
    /// </returns>
    internal static string? NormalizeIpAddress(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return null;
        }

        var trimmed = host.AsSpan().Trim();
        if (!TryParseAddress(trimmed, out var address) ||
            // IPAddress also takes a short form, so a host name of digits such as "1234" would be an IPv4 address.
            (address.AddressFamily == AddressFamily.InterNetwork && trimmed.Count('.') != 3))
        {
            return null;
        }

        return (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).ToString();
    }

    /// <returns>The first label of a host name in lower case, without port, or null for an IP address.</returns>
    internal static string? GetHostLabel(string? host)
    {
        if (string.IsNullOrWhiteSpace(host) || NormalizeIpAddress(host) is not null)
        {
            return null;
        }

        var label = host.AsSpan().Trim();
        var end = label.IndexOfAny('.', ':');
        if (end >= 0)
        {
            label = label[..end];
        }

        return label.IsEmpty ? null : label.ToString().ToLowerInvariant();
    }

    private static bool TryParseAddress(ReadOnlySpan<char> host, [NotNullWhen(true)] out IPAddress? address)
    {
        if (IPAddress.TryParse(host.Trim("[]"), out address))
        {
            return true;
        }

        address = IPEndPoint.TryParse(host, out var endPoint) ? endPoint.Address : null;
        return address is not null;
    }
}
