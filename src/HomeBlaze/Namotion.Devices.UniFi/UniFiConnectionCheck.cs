using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.UniFi.Client;

namespace Namotion.Devices.UniFi;

/// <summary>
/// A site a setup dialog offers.
/// </summary>
/// <param name="Name">The name to show: the site's name, else its internal reference, else its id.</param>
/// <param name="Value">
/// The value to store in <see cref="UniFiConsole.Site"/>: the site's internal reference, which a rename does not change,
/// else its name, else its id.
/// </param>
public sealed record UniFiSiteOption(string Name, string Value);

/// <summary>
/// The result of a connection check.
/// </summary>
/// <param name="IsSuccess">Whether the console accepted the API key and listed its sites.</param>
/// <param name="HostAddress">
/// The host address exactly as checked, normalized (trimmed, brackets stripped for IPv6 without a port), for a setup
/// dialog to save alongside the other settings. Null when the input was invalid, since no address was ever checked.
/// </param>
/// <param name="ErrorMessage">Why the check failed, or null on success.</param>
/// <param name="ApplicationVersion">The version of the Network application, or null on failure.</param>
/// <param name="Sites">The sites of the console that can be configured, empty on failure.</param>
/// <param name="PublicKeyPin">The key the console presented, to store in <see cref="UniFiConsole.PublicKeyPin"/>.</param>
/// <param name="CertificateFingerprint">The SHA-256 fingerprint of the console's certificate, the form browsers show, for the user to compare.</param>
public sealed record UniFiConnectionCheckResult(
    bool IsSuccess,
    string? HostAddress,
    string? ErrorMessage,
    string? ApplicationVersion,
    IReadOnlyList<UniFiSiteOption> Sites,
    string? PublicKeyPin,
    string? CertificateFingerprint);

/// <summary>
/// Reads a console once, for a setup dialog or a standalone host to confirm the address, the API key and the
/// certificate before saving them.
/// </summary>
public static class UniFiConnectionCheck
{
    /// <summary>
    /// The error a check reports for a host address <see cref="TryNormalizeHostAddress"/> rejects.
    /// </summary>
    public const string InvalidHostAddressMessage = "Enter the console's IP address or host name without https://, with a port only when it is not 443.";

    /// <summary>
    /// Connects to the console, trusting the key it presents, and reads its version and sites. Never throws for a
    /// failed check, including a malformed host address: a failure is reported in the result. Cancellation still
    /// propagates.
    /// </summary>
    /// <param name="hostAddress">The host address with the rules of <see cref="TryNormalizeHostAddress"/>.</param>
    /// <param name="apiKey">The API key; never part of the result.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    public static async Task<UniFiConnectionCheckResult> CheckAsync(string hostAddress, string apiKey, CancellationToken cancellationToken)
    {
        if (!TryNormalizeHostAddress(hostAddress, out var host))
        {
            return Failure(null, InvalidHostAddressMessage);
        }

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return Failure(host, UniFiStatusMessages.NoApiKey);
        }

        UniFiConnection connection;
        try
        {
            connection = UniFiConnection.Create(new UniFiConnectionOptions(host, apiKey, null), NullLogger.Instance);
        }
        catch (ArgumentException)
        {
            return Failure(null, InvalidHostAddressMessage);
        }

        using (connection)
        {
            return await CheckAsync(connection, host, cancellationToken);
        }
    }

    private static async Task<UniFiConnectionCheckResult> CheckAsync(UniFiConnection connection, string host, CancellationToken cancellationToken)
    {
        try
        {
            var version = await connection.GetApplicationVersionAsync(cancellationToken);
            var sites = await connection.GetSitesAsync(cancellationToken);
            var siteOptions = new List<UniFiSiteOption>(sites.Count);
            foreach (var site in sites)
            {
                if (UniFiSiteResolver.CreateOption(site) is { } option)
                {
                    siteOptions.Add(option);
                }
            }

            return new UniFiConnectionCheckResult(
                true, host, null, version, siteOptions, connection.TrustedPublicKeyPin, connection.PresentedCertificate?.Fingerprint);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested && IsHandledFailure(exception))
        {
            return Failure(host, UniFiStatusMessages.Describe(exception));
        }
    }

    /// <summary>
    /// Validates a host address: an IPv4 address, an IPv6 address with or without brackets, or a host name, including
    /// an internationalized one, optionally followed by a port (an IPv6 address then in brackets). Anything with a
    /// scheme, a path, embedded whitespace or an IPv6 zone id is rejected.
    /// </summary>
    /// <param name="input">The host address as entered.</param>
    /// <param name="normalized">
    /// The address trimmed and, for IPv6 without a port, without brackets, as a console's
    /// <see cref="UniFiConsole.HostAddress"/> stores it; empty when the input is rejected.
    /// </param>
    /// <returns>Whether the input is a valid host address.</returns>
    public static bool TryNormalizeHostAddress(string? input, out string normalized)
    {
        normalized = string.Empty;
        var value = input?.Trim() ?? string.Empty;
        if (!IsBareHost(value))
        {
            return false;
        }

        var (hostName, port, wasBracketed) = SplitHostAndPort(value);
        var hostNameType = Uri.CheckHostName(hostName);
        if (hostNameType == UriHostNameType.Unknown || (wasBracketed && hostNameType != UriHostNameType.IPv6))
        {
            return false;
        }

        if (port is null)
        {
            normalized = hostName;
            return true;
        }

        if (!TryParsePort(port, out var portNumber))
        {
            return false;
        }

        normalized = hostNameType == UriHostNameType.IPv6 ? $"[{hostName}]:{portNumber}" : $"{hostName}:{portNumber}";
        return true;
    }

    private static bool TryParsePort(string port, out int portNumber) =>
        int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out portNumber) && portNumber is >= 1 and <= 65535;

    /// <returns>Whether the value is not empty and has no whitespace, control character, scheme, path, query, user or zone id.</returns>
    // Uri.CheckHostName accepts anything after the % of an IPv6 zone id. In "fe80::1%@evil.example?" the ? (or #)
    // makes Uri read "[fe80::1%" as user info and evil.example as the host, which would get the API key.
    private static bool IsBareHost(string value) =>
        value.Length > 0 &&
        !value.Any(character => char.IsWhiteSpace(character) || char.IsControl(character)) &&
        value.AsSpan().IndexOfAny(@"/?#@\%") < 0;

    /// <returns>
    /// The host to check (the part inside brackets, otherwise the whole value up to a port), the port text or null
    /// when none follows (after a single colon or after a closing bracket), and whether the host came from inside
    /// brackets (valid only for an IPv6 literal, never for a host name).
    /// </returns>
    private static (string HostName, string? Port, bool WasBracketed) SplitHostAndPort(string value)
    {
        if (value.StartsWith('['))
        {
            var end = value.IndexOf(']');
            if (end < 0)
            {
                // The host keeps its opening bracket, which no host name type accepts.
                return (value, null, true);
            }

            var rest = value[(end + 1)..];
            if (rest.Length == 0)
            {
                return (value[1..end], null, true);
            }

            // Anything after the bracket but a colon makes the port empty, which no port accepts.
            return (value[1..end], rest.StartsWith(':') ? rest[1..] : string.Empty, true);
        }

        // An IPv6 literal without brackets has several colons; a single one separates a port.
        var colon = value.IndexOf(':');
        return colon >= 0 && colon == value.LastIndexOf(':')
            ? (value[..colon], value[(colon + 1)..], false)
            : (value, null, false);
    }

    private static UniFiConnectionCheckResult Failure(string? hostAddress, string message) =>
        new(false, hostAddress, message, null, [], null, null);

    /// <returns>Whether an exception from reading the console is a reportable failure, as opposed to a programming error.</returns>
    private static bool IsHandledFailure(Exception exception) =>
        exception is UniFiException or HttpRequestException or TaskCanceledException or TimeoutException;
}
