using System.Text.Json;

namespace Namotion.Devices.Philips.Hue;

/// <summary>
/// Reads the ID that the bridge at a host address reports, without an app key.
/// </summary>
internal static class HueBridgeIdentity
{
    internal const int MaximumResponseBytes = 16 * 1024;

    /// <summary>
    /// Creates a handler that follows no redirects, so no other host answers for the requested one.
    /// </summary>
    public static HttpMessageHandler CreateHandler() => new HttpClientHandler
    {
        AllowAutoRedirect = false,
        ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
    };

    /// <summary>
    /// Gets the base address for <paramref name="hostAddress"/>, or null when it is anything but a host with an
    /// optional port.
    /// </summary>
    public static Uri? TryCreateBaseAddress(string hostAddress)
    {
        // Must match how LocalHueApi builds its base address, so that the app key goes to the host that was checked.
        return Uri.TryCreate("https://" + hostAddress + "/", UriKind.Absolute, out var baseAddress) &&
               baseAddress.UserInfo.Length == 0 &&
               baseAddress.PathAndQuery == "/" &&
               baseAddress.Fragment.Length == 0
            ? baseAddress
            : null;
    }

    /// <summary>
    /// Reads the bridge ID from the unauthenticated config resource and disposes <paramref name="handler"/>.
    /// </summary>
    public static async Task<string> ReadBridgeIdAsync(
        HttpMessageHandler handler, Uri baseAddress, CancellationToken cancellationToken)
    {
        using var httpClient = new HttpClient(handler) { MaxResponseContentBufferSize = MaximumResponseBytes };
        var content = await httpClient.GetByteArrayAsync(new Uri(baseAddress, "api/config"), cancellationToken);

        using var document = JsonDocument.Parse(content);
        var bridgeId = document.RootElement.GetProperty("bridgeid").GetString();
        return string.IsNullOrEmpty(bridgeId)
            ? throw new InvalidDataException("The device reports no bridge ID.")
            : bridgeId;
    }
}
