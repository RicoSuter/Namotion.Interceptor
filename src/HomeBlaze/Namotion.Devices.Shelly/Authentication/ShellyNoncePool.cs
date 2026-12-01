namespace Namotion.Devices.Shelly.Authentication;

/// <summary>
/// Keeps the nonces that no request uses at the moment.
/// </summary>
internal sealed class ShellyNoncePool(TimeProvider timeProvider)
{
    // Below the limits of the device (1 hour and 30,000 uses), because it can answer 429 instead of a new challenge
    // when a nonce has expired.
    private static readonly TimeSpan MaximumAge = TimeSpan.FromMinutes(50);
    private const int MaximumUses = 25_000;

    /// <summary>
    /// Each idle nonce can cause a failure when the password changes on the device. Two are enough for a poll and a command.
    /// </summary>
    public const int MaximumIdle = 2;

    private readonly Lock _lock = new();

    // The most used one is first.
    private readonly List<ShellyNonce> _idle = new(MaximumIdle + 1);

    public ShellyNonce Create(ShellyChallenge challenge) => new(challenge, timeProvider.GetTimestamp());

    /// <returns>An idle nonce for the exclusive use of one request, or <c>null</c> when a new challenge is needed.</returns>
    public ShellyNonce? Rent()
    {
        lock (_lock)
        {
            while (_idle.Count > 0)
            {
                var nonce = _idle[0];
                _idle.RemoveAt(0);
                if (nonce.UseCount < MaximumUses && timeProvider.GetElapsedTime(nonce.IssuedTimestamp) < MaximumAge)
                    return nonce;
            }

            return null;
        }
    }

    /// <summary>
    /// Keeps the nonce for another request, unless enough with more uses are idle. It must not be called when the request
    /// was sent and got no answer, because the device can still receive it.
    /// </summary>
    public void Return(ShellyNonce nonce)
    {
        lock (_lock)
        {
            // The device keeps 32 nonces and can only replace those that were used once. Dropping one that was used more
            // would block its slot for an hour.
            _idle.Insert(_idle.TakeWhile(idle => idle.UseCount >= nonce.UseCount).Count(), nonce);
            if (_idle.Count > MaximumIdle)
                _idle.RemoveAt(MaximumIdle);
        }
    }
}
