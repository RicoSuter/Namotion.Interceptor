namespace Namotion.Matter;

/// <summary>A Thread network that a controller stores for commissioning, without its keys.</summary>
/// <param name="Id">The entry's ID.</param>
/// <param name="NetworkName">The network name, or null when the entry is not set or the controller cannot read its dataset.</param>
/// <param name="ExtendedPanId">The extended PAN ID as 16 upper-case hex digits, or null when the entry is not set or the controller cannot read its dataset.</param>
public sealed record MatterThreadCredentialSummary(string Id, string? NetworkName, string? ExtendedPanId)
{
    /// <summary>
    /// The ID of the entry that commissioning uses unless it names another. It is always listed;
    /// <see cref="MatterServerInfo.ThreadCredentialsSet"/> says whether it is set.
    /// </summary>
    public const string DefaultId = "default";
}
