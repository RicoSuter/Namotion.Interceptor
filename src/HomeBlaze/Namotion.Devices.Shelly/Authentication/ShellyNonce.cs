namespace Namotion.Devices.Shelly.Authentication;

/// <summary>
/// A nonce of the device with the number of its uses. Only one request uses it at a time.
/// </summary>
internal sealed class ShellyNonce(ShellyChallenge challenge, long issuedTimestamp, int generation)
{
    public ShellyChallenge Challenge { get; } = challenge;

    public long IssuedTimestamp { get; } = issuedTimestamp;

    /// <summary>Gets the generation of the pool in which the nonce was created.</summary>
    public int Generation { get; } = generation;

    public int UseCount { get; set; }
}
