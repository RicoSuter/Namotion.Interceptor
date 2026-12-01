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
    private readonly Stack<ShellyNonce> _idle = new(MaximumIdle);
    private int _generation;

    /// <summary>
    /// Creates a nonce that its request uses and then returns. Its generation must have been read before the challenge was
    /// requested, so that <see cref="Return"/> does not keep a nonce from before a <see cref="Clear"/>.
    /// </summary>
    public ShellyNonce Create(ShellyChallenge challenge, int generation) => new(challenge, timeProvider.GetTimestamp(), generation);

    public int Generation
    {
        get
        {
            lock (_lock)
            {
                return _generation;
            }
        }
    }

    /// <returns>An idle nonce for the exclusive use of one request, or <c>null</c> when a new challenge is needed.</returns>
    public ShellyNonce? Rent()
    {
        lock (_lock)
        {
            while (_idle.TryPop(out var nonce))
            {
                if (nonce.UseCount < MaximumUses && timeProvider.GetElapsedTime(nonce.IssuedTimestamp) < MaximumAge)
                    return nonce;
            }

            return null;
        }
    }

    /// <summary>
    /// Keeps the nonce for another request, unless enough are idle or the pool was cleared since the nonce was created. It
    /// must not be called when the request failed without an answer, because the device can still receive that request.
    /// </summary>
    public void Return(ShellyNonce nonce)
    {
        lock (_lock)
        {
            if (nonce.Generation == _generation && _idle.Count < MaximumIdle)
                _idle.Push(nonce);
        }
    }

    /// <summary>
    /// Drops all nonces, also those in use, whose requests return them later.
    /// </summary>
    public void Clear()
    {
        lock (_lock)
        {
            _generation++;
            _idle.Clear();
        }
    }
}
