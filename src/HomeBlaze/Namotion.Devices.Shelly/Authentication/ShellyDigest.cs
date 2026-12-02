using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Namotion.Devices.Shelly.Authentication;

/// <summary>
/// Calculates the SHA-256 digest (RFC 7616 with <c>qop=auth</c>) that answers a challenge.
/// </summary>
/// <remarks>
/// The <c>Authorization</c> header hashes the method and the URI on every firmware. Only the <c>auth</c> object of an RPC
/// frame hashes <c>dummy_method:dummy_uri</c> instead.
/// </remarks>
internal static class ShellyDigest
{
    private const string Username = "admin";

    /// <summary>
    /// Creates the parameter of an <c>Authorization</c> header with the scheme <c>Digest</c>.
    /// </summary>
    /// <remarks>
    /// The URI is the request target as sent, with its query. It must not contain a comma, because firmware before 2.0.1
    /// splits the parameters at commas inside quotes.
    /// </remarks>
    public static string CreateHeaderParameter(
        string password, string realm, string nonce, int count, string clientNonce, string method, string uri)
    {
        var countText = FormatCount(count);
        var response = ComputeResponse(Username, realm, password, nonce, countText, clientNonce, method, uri);
        return $"username=\"{Username}\", realm=\"{realm}\", nonce=\"{nonce}\", uri=\"{uri}\", " +
            $"algorithm=SHA-256, qop=auth, nc={countText}, cnonce=\"{clientNonce}\", response=\"{response}\"";
    }

    /// <summary>
    /// Creates the <c>auth</c> object of the first RPC frame that answers the challenge.
    /// </summary>
    public static JsonObject CreateFrame(string password, ShellyChallenge challenge, int clientNonce)
    {
        var count = challenge.LegacyCount ?? FormatCount(1);
        var frame = new JsonObject
        {
            ["realm"] = challenge.Realm,
            ["username"] = Username,
            ["nonce"] = challenge.LegacyCount is null ? challenge.Nonce : JsonNode.Parse(challenge.Nonce),
            ["cnonce"] = clientNonce,
            ["response"] = ComputeResponse(
                Username, challenge.Realm, password, challenge.Nonce, count,
                clientNonce.ToString(CultureInfo.InvariantCulture), "dummy_method", "dummy_uri"),
            ["algorithm"] = "SHA-256"
        };

        // Firmware before 2.0.0 takes the count from its own challenge, not from the frame.
        if (challenge.LegacyCount is null)
            frame["nc"] = count;

        return frame;
    }

    public static string ComputeResponse(
        string username, string realm, string password, string nonce, string count, string clientNonce, string method, string uri)
    {
        var credentialsHash = Hash($"{username}:{realm}:{password}");
        return Hash($"{credentialsHash}:{nonce}:{count}:{clientNonce}:auth:{Hash($"{method}:{uri}")}");
    }

    private static string FormatCount(int count) => count.ToString("x8", CultureInfo.InvariantCulture);

    private static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
