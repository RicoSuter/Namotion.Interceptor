using System.Net;

namespace HomeBlaze.Services.Clients;

/// <summary>
/// What the HTTP request that opened a circuit tells about its browser.
/// </summary>
/// <param name="IpAddress">The remote IP address in text form, or null when unknown.</param>
/// <param name="UserAgent">The user agent without control characters, cut to <see cref="MaximumUserAgentLength"/>, or null when empty.</param>
public sealed record ClientRequestDetails(string? IpAddress, string? UserAgent)
{
    /// <summary>
    /// The longest user agent that is kept.
    /// </summary>
    public const int MaximumUserAgentLength = 512;

    /// <summary>
    /// Details of a circuit whose request is unknown.
    /// </summary>
    public static ClientRequestDetails None { get; } = new(null, null);

    /// <summary>
    /// Creates the details of a request. An IPv4 address mapped to IPv6 is shown as IPv4, and the user agent is
    /// cleaned of control characters and cut to <see cref="MaximumUserAgentLength"/>, as it comes from the client.
    /// </summary>
    public static ClientRequestDetails Create(IPAddress? remoteAddress, string? userAgent)
    {
        var ipAddress = remoteAddress is null
            ? null
            : (remoteAddress.IsIPv4MappedToIPv6 ? remoteAddress.MapToIPv4() : remoteAddress).ToString();

        return new ClientRequestDetails(ipAddress, CleanUserAgent(userAgent));
    }

    private static string? CleanUserAgent(string? userAgent)
    {
        if (string.IsNullOrEmpty(userAgent))
        {
            return null;
        }

        var needsCleaning = userAgent.Length > MaximumUserAgentLength;
        if (!needsCleaning)
        {
            foreach (var character in userAgent)
            {
                if (char.IsControl(character))
                {
                    needsCleaning = true;
                    break;
                }
            }
        }

        if (!needsCleaning)
        {
            return userAgent;
        }

        Span<char> buffer = stackalloc char[MaximumUserAgentLength];
        var length = 0;
        foreach (var character in userAgent)
        {
            if (char.IsControl(character))
            {
                continue;
            }

            buffer[length++] = character;
            if (length == MaximumUserAgentLength)
            {
                break;
            }
        }

        return length == 0 ? null : new string(buffer[..length]);
    }
}
