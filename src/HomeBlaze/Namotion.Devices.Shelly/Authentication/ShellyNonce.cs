namespace Namotion.Devices.Shelly.Authentication;

/// <summary>
/// A nonce of the device with the number of its uses. Only one request uses it at a time.
/// </summary>
internal sealed class ShellyNonce(ShellyChallenge challenge, long issuedTimestamp)
{
    public ShellyChallenge Challenge { get; } = challenge;

    public long IssuedTimestamp { get; } = issuedTimestamp;

    public int UseCount { get; set; }
}
