namespace Namotion.Matter;

/// <summary>The credentials a controller stores for commissioning, without their secrets.</summary>
/// <param name="Wifi">The Wi-Fi networks.</param>
/// <param name="Thread">The Thread networks.</param>
public sealed record MatterCredentialSummaries(
    IReadOnlyList<MatterWifiCredentialSummary> Wifi,
    IReadOnlyList<MatterThreadCredentialSummary> Thread)
{
    /// <summary>
    /// The ID of the entry that commissioning uses. It is always listed; <see cref="MatterServerInfo.WifiCredentialsSet"/>
    /// and <see cref="MatterServerInfo.ThreadCredentialsSet"/> say whether it is set.
    /// </summary>
    public const string DefaultId = "default";
}

/// <summary>A stored Wi-Fi network without its password.</summary>
/// <param name="Id">The entry's ID.</param>
/// <param name="Ssid">The network name, empty when the entry is not set.</param>
public sealed record MatterWifiCredentialSummary(string Id, string Ssid);

/// <summary>A stored Thread network without its keys.</summary>
/// <param name="Id">The entry's ID.</param>
/// <param name="NetworkName">The network name, or null when the entry is not set or the controller cannot read its dataset.</param>
/// <param name="ExtendedPanId">The extended PAN ID as 16 upper-case hex digits, or null when the entry is not set or the controller cannot read its dataset.</param>
public sealed record MatterThreadCredentialSummary(string Id, string? NetworkName, string? ExtendedPanId);
