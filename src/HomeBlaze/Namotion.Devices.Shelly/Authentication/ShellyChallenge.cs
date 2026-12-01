using System.Text.Json;
using System.Text.RegularExpressions;

namespace Namotion.Devices.Shelly.Authentication;

/// <summary>
/// A SHA-256 digest challenge of the device. Other schemes and algorithms are not parsed, so they are never answered.
/// </summary>
internal sealed partial class ShellyChallenge
{
    private const string Algorithm = "SHA-256";

    private ShellyChallenge(string realm, string nonce, bool isStale)
    {
        Realm = realm;
        Nonce = nonce;
        IsStale = isStale;
    }

    public string Realm { get; }

    public string Nonce { get; }

    /// <summary>Gets a value indicating whether only the nonce of the request expired, so the password was not rejected.</summary>
    public bool IsStale { get; }

    /// <summary>Gets a value indicating whether the nonce is a JSON number, which firmware before 2.0.0 requires back as one.</summary>
    public bool IsNonceNumeric { get; private init; }

    /// <summary>Gets the count that a WebSocket challenge of firmware before 2.0.0 dictates, or <c>null</c> when the client counts.</summary>
    public string? LegacyCount { get; private init; }

    /// <summary>
    /// Parses a <c>WWW-Authenticate</c> header.
    /// </summary>
    /// <returns><c>null</c> when it is not a supported challenge.</returns>
    public static ShellyChallenge? ParseHeader(string scheme, string? parameter)
    {
        if (!scheme.Equals("Digest", StringComparison.OrdinalIgnoreCase) || parameter is null)
            return null;

        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in HeaderParameterRegex().Matches(parameter))
        {
            parameters.TryAdd(match.Groups["name"].Value, match.Groups["quoted"].Success ? match.Groups["quoted"].Value : match.Groups["token"].Value);
        }

        if (!parameters.GetValueOrDefault("qop", string.Empty).Split(',').Any(qop => qop.Trim() == "auth"))
            return null;

        return Create(
            parameters.GetValueOrDefault("algorithm"),
            parameters.GetValueOrDefault("realm"),
            parameters.GetValueOrDefault("nonce"),
            parameters.GetValueOrDefault("stale", string.Empty).Equals("true", StringComparison.OrdinalIgnoreCase),
            isNonceNumeric: false,
            legacyCount: null);
    }

    /// <summary>
    /// Parses the message of a WebSocket error 401, which is JSON in a string.
    /// </summary>
    /// <returns><c>null</c> when it is not a supported challenge.</returns>
    public static ShellyChallenge? ParseMessage(string message)
    {
        try
        {
            using var document = JsonDocument.Parse(message);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || GetText(root, "auth_type") != "digest")
                return null;

            var isNonceNumeric = root.TryGetProperty("nonce", out var nonce) && nonce.ValueKind == JsonValueKind.Number;
            return Create(
                GetText(root, "algorithm"),
                GetText(root, "realm"),
                GetText(root, "nonce"),
                root.TryGetProperty("stale", out var stale) && stale.ValueKind == JsonValueKind.True,
                isNonceNumeric,
                GetText(root, "nc") ?? (isNonceNumeric ? "1" : null));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static ShellyChallenge? Create(
        string? algorithm, string? realm, string? nonce, bool isStale, bool isNonceNumeric, string? legacyCount)
    {
        return Algorithm.Equals(algorithm, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(realm) && !string.IsNullOrEmpty(nonce)
            ? new ShellyChallenge(realm, nonce, isStale) { IsNonceNumeric = isNonceNumeric, LegacyCount = legacyCount }
            : null;
    }

    private static string? GetText(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var property)
            ? property.ValueKind switch
            {
                JsonValueKind.String => property.GetString(),
                JsonValueKind.Number => property.GetRawText(),
                _ => null
            }
            : null;
    }

    // A quoted value with an escape matches neither alternative: it would have to be escaped again in the answer.
    [GeneratedRegex("""(?:^|,)\s*(?<name>\w+)\s*=\s*(?:"(?<quoted>[^"\\]*)"|(?<token>[^\s",]+))\s*(?=,|$)""")]
    private static partial Regex HeaderParameterRegex();
}
