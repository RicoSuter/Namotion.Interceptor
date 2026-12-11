namespace Namotion.Devices.UniFi.Setup;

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
