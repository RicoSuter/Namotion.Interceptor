using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;

namespace HomeBlaze.Authentication.Components.RateLimiting;

/// <summary>
/// The partitions of <see cref="AuthenticationWebExtensions.LoginRateLimitPolicy"/>: posts are limited to 10 per minute
/// per IPv4 address or IPv6 /64 network, as one host usually holds a whole /64, and posts without a client address share
/// one such limit. Other requests than posts are not limited.
/// </summary>
internal static class LoginRateLimit
{
    /// <summary>The posts that one address may send per minute.</summary>
    public const int PermitLimit = 10;

    private const string NoAddressKey = "no address";

    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    public static RateLimitPartition<string> GetPartition(HttpContext context)
    {
        if (!HttpMethods.IsPost(context.Request.Method))
        {
            return RateLimitPartition.GetNoLimiter(string.Empty);
        }

        return RateLimitPartition.GetFixedWindowLimiter(GetKey(context.Connection.RemoteIpAddress), _ => new FixedWindowRateLimiterOptions { PermitLimit = PermitLimit, Window = Window });
    }

    /// <summary>
    /// Gets the partition key of <paramref name="address"/>: the IPv4 address, or the IPv6 /64 network; one key shared by
    /// every request without a client address when it is null.
    /// </summary>
    public static string GetKey(IPAddress? address)
    {
        if (address is null)
        {
            return NoAddressKey;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return address.ToString();
        }

        Span<byte> bytes = stackalloc byte[16];
        address.TryWriteBytes(bytes, out _);
        bytes[8..].Clear();
        return new IPAddress(bytes) + "/64";
    }
}
