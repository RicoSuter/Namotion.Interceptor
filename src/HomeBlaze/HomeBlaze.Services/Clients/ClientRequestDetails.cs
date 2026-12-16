using System.Net;
using System.Text.Json.Serialization;

namespace HomeBlaze.Services.Clients;

/// <summary>
/// What the HTTP request that opened a circuit tells about its browser.
/// </summary>
/// <remarks>Instances come from <see cref="Create"/> or <see cref="None"/>, so the user agent is always cleaned.</remarks>
public sealed record ClientRequestDetails
{
    // Non-public so only Create and None build instances; the JSON constructor lets the persisted prerender state round-trip.
    [JsonConstructor]
    private ClientRequestDetails(string? ipAddress, string? userAgent)
    {
        IpAddress = ipAddress;
        UserAgent = userAgent;
    }

    /// <summary>
    /// The remote IP address in text form, or null when unknown.
    /// </summary>
    public string? IpAddress { get; }

    /// <summary>
    /// The user agent as cleaned by <see cref="Create"/>, or null when empty.
    /// </summary>
    public string? UserAgent { get; }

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

        // The two ranges are exactly the characters for which char.IsControl is true.
        var span = userAgent.AsSpan();
        var needsCleaning = userAgent.Length > MaximumUserAgentLength
            || span.ContainsAnyInRange('\0', '\x1F')
            || span.ContainsAnyInRange('\x7F', '\x9F');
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
