namespace HomeBlaze.Energy.Control.Notifications;

/// <summary>
/// The way of one message to the owner.
/// </summary>
internal sealed class Delivery
{
    private static readonly TimeSpan FirstRetryInterval = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan LongestRetryInterval = TimeSpan.FromHours(1);

    private Task<bool>? _attempt;
    private TimeSpan _retryInterval = FirstRetryInterval;
    private TimeSpan _attemptedAt;

    /// <summary>
    /// Whether the message has reached somebody.
    /// </summary>
    public bool IsDone => _attempt is { IsCompletedSuccessfully: true, Result: true };

    /// <summary>
    /// Sends the message, and again after some time when it has reached nobody, for example because the internet connection is the problem.
    /// </summary>
    /// <param name="now">The time of the clock of the caller that only runs forward.</param>
    /// <param name="send">Sends it in the background and says whether it has reached somebody. Must not throw.</param>
    public void Send(TimeSpan now, Func<Task<bool>> send)
    {
        if (_attempt is null)
        {
            (_attempt, _attemptedAt) = (send(), now);
        }
        else if (_attempt is { IsCompletedSuccessfully: true, Result: false } && now - _attemptedAt >= _retryInterval)
        {
            (_attempt, _attemptedAt) = (send(), now);
            _retryInterval = _retryInterval * 2 < LongestRetryInterval ? _retryInterval * 2 : LongestRetryInterval;
        }
    }
}
