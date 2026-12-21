using System.Text;

namespace Namotion.Devices.UniFi.Client;

/// <summary>
/// The options of a connection. <see cref="ToString"/> never includes the API key.
/// </summary>
/// <param name="HostAddress">The host name or IP address of the console.</param>
/// <param name="ApiKey">The API key sent as X-API-Key.</param>
/// <param name="PublicKeyPin">The pinned key, or null to trust the key the console presents first.</param>
internal sealed record UniFiConnectionOptions(string HostAddress, string ApiKey, string? PublicKeyPin)
{
    private bool PrintMembers(StringBuilder builder)
    {
        builder
            .Append("HostAddress = ").Append(HostAddress)
            .Append(", PublicKeyPin = ").Append(PublicKeyPin);
        return true;
    }
}
