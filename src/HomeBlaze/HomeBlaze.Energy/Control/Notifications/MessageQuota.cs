namespace HomeBlaze.Energy.Control.Notifications;

/// <summary>
/// Limits the messages about one kind of incident at one load, or of the whole manager, to one a day and one about its end. It counts what is not told.
/// The caller decides whether something is worth one more.
/// </summary>
internal sealed class MessageQuota
{
    private static readonly TimeSpan Period = TimeSpan.FromHours(24);

    private TimeSpan? _usedAt;
    private TimeSpan? _countedAt;

    /// <summary>
    /// How often it has happened since <see cref="Since"/>, with the last time.
    /// </summary>
    public int Count { get; private set; }

    /// <summary>
    /// When the first one of them began.
    /// </summary>
    public DateTimeOffset Since { get; private set; }

    /// <summary>
    /// Whether the owner knows about a problem, but not about its end.
    /// </summary>
    public bool OwesEnd { get; set; }

    /// <summary>
    /// Whether there was a message in the last 24 hours.
    /// </summary>
    public bool IsUsed(TimeSpan now) => _usedAt is { } usedAt && now - usedAt < Period;

    /// <summary>
    /// Counts an incident. After a day without one, the count starts again.
    /// </summary>
    /// <param name="time">When it has begun.</param>
    /// <param name="now">The time of the clock of the caller that only runs forward.</param>
    public void Add(DateTimeOffset time, TimeSpan now)
    {
        if (_countedAt is not { } countedAt || (now - countedAt >= Period && !IsUsed(now)))
        {
            (Count, Since) = (0, time);
        }

        (Count, _countedAt) = (Count + 1, now);
    }

    /// <summary>
    /// Begins the next 24 hours, because the owner has got a message.
    /// </summary>
    /// <inheritdoc cref="Add" path="/param"/>
    public void Use(DateTimeOffset time, TimeSpan now) => (_usedAt, _countedAt, Count, Since, OwesEnd) = (now, now, 1, time, true);
}
