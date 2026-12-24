namespace HomeBlaze.Energy.Control.Notifications;

/// <summary>
/// Something that the owner may get a message about, and another one when it is solved.
/// </summary>
/// <param name="kind">What it is.</param>
/// <param name="loadName">The name of the load in <see cref="EnergyManager.Loads"/>, or null for the whole manager.</param>
/// <param name="time">When it has begun.</param>
/// <param name="details">What is known about it for the user, or null.</param>
/// <param name="startedAt">When it has begun, on the clock of the caller that only runs forward.</param>
internal sealed class Incident(IncidentKind kind, string? loadName, DateTimeOffset time, string? details, TimeSpan startedAt)
{
    private TimeSpan? _solvedSince;

    /// <summary>
    /// What it is.
    /// </summary>
    public IncidentKind Kind { get; } = kind;

    /// <summary>
    /// The name of the load, or null for the whole manager.
    /// </summary>
    public string? LoadName { get; } = loadName;

    /// <summary>
    /// When it has begun.
    /// </summary>
    public DateTimeOffset Time { get; } = time;

    /// <summary>
    /// What is known about it for the user, or null.
    /// </summary>
    public string? Details { get; } = details;

    /// <summary>
    /// When it has begun, on the clock of the caller.
    /// </summary>
    public TimeSpan StartedAt { get; } = startedAt;

    /// <summary>
    /// The message about it.
    /// </summary>
    public Delivery Message { get; } = new();

    /// <summary>
    /// The message about its end, or null as long as it has not ended.
    /// </summary>
    public Delivery? EndMessage { get; set; }

    /// <summary>
    /// Whether the <see cref="MessageQuota"/> knows that the owner has got the message.
    /// </summary>
    public bool IsBooked { get; set; }

    /// <summary>
    /// Whether it has lasted long enough to count.
    /// </summary>
    public bool IsCounted { get; set; }

    /// <summary>
    /// Whether nothing is left to tell, although it goes on.
    /// </summary>
    public bool IsClosed { get; set; }

    /// <summary>
    /// Follows whether it is solved, and returns for how long it has been without interruption.
    /// </summary>
    public TimeSpan FollowSolution(bool isSolved, TimeSpan now)
    {
        _solvedSince = isSolved ? _solvedSince ?? now : null;
        return now - (_solvedSince ?? now);
    }
}
