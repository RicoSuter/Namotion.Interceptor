namespace HomeBlaze.Energy.Control.Sessions;

/// <summary>
/// Leaves a charger alone whose serial number was not known before, for as long as the correction of a mistyped number usually takes. It can be somebody
/// else's, whose car must not stay paused after the correction.
/// </summary>
/// <param name="since">Since when it is left alone, or null when it can be controlled.</param>
/// <param name="followedAt">When the charger was followed last before a restart, or null when that is not known.</param>
/// <param name="isInterrupted">
/// Whether another charger can have been at its place since then. The same wrong number can be back after a correction, so the time begins again.
/// </param>
internal sealed class NewChargerWait(DateTimeOffset? since = null, DateTimeOffset? followedAt = null, bool isInterrupted = false)
{
    private static readonly TimeSpan WaitingTime = TimeSpan.FromMinutes(15);

    // Longer than some steps of the control and the time between two savings.
    private static readonly TimeSpan MaximumGap = TimeSpan.FromMinutes(2);

    private bool _isInterrupted = isInterrupted;

    /// <summary>
    /// Since when the charger is left alone, or null when it can be controlled.
    /// </summary>
    public DateTimeOffset? Since { get; private set; } = since;

    /// <summary>
    /// When the charger was followed last, or null when it never was.
    /// </summary>
    public DateTimeOffset? FollowedAt { get; private set; } = followedAt;

    /// <summary>
    /// Until when the charger is left alone, or null when it can be controlled.
    /// </summary>
    public DateTimeOffset? Until => Since + WaitingTime;

    /// <summary>
    /// Begins to leave the charger alone.
    /// </summary>
    public void Begin(DateTimeOffset now) => (Since, FollowedAt, _isInterrupted) = (now, now, false);

    /// <summary>
    /// Ends it, because no other charger is missing anymore.
    /// </summary>
    public void End() => Since = null;

    /// <summary>
    /// Takes the next reading.
    /// </summary>
    /// <param name="hasAnswered">Whether the charger has answered.</param>
    /// <param name="now">The current time.</param>
    public void Follow(bool hasAnswered, DateTimeOffset now)
    {
        _isInterrupted |= now - FollowedAt > MaximumGap;
        FollowedAt = now;
        if (Since is null)
        {
            return;
        }

        // Also before it has answered, because that is what the next start finds. A clock that was set back must not make it longer.
        if (_isInterrupted || Since > now)
        {
            Since = now;
        }
        else if (hasAnswered && now >= Until)
        {
            Since = null;
        }

        _isInterrupted &= !hasAnswered;
    }
}
