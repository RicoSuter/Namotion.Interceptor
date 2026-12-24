namespace HomeBlaze.Energy.Loads.Chargers;

/// <summary>
/// The last command of a kind that was sent to a charger, again and again as long as its value stays the same.
/// </summary>
/// <param name="Value">What the command sets.</param>
/// <param name="FirstSentAt">When the value was sent for the first time after another one.</param>
/// <param name="LastSentAt">When it was sent last.</param>
/// <param name="IsAccepted">Whether the charger accepted the last one. One that failed may still take effect.</param>
internal sealed record SentCommand<T>(T Value, DateTimeOffset FirstSentAt, DateTimeOffset LastSentAt, bool IsAccepted)
    where T : struct, IEquatable<T>
{
    /// <summary>
    /// Creates the command that is sent now.
    /// </summary>
    public static SentCommand<T> Send(SentCommand<T>? last, T value, DateTimeOffset now) =>
        last is not null && last.Value.Equals(value)
            ? last with { LastSentAt = now, IsAccepted = false }
            : new SentCommand<T>(value, now, now, IsAccepted: false);

    /// <summary>
    /// Creates the command after the charger has answered or not. It can have taken effect until then.
    /// </summary>
    public SentCommand<T> Complete(bool isAccepted, DateTimeOffset now) => this with
    {
        LastSentAt = now,
        IsAccepted = isAccepted
    };

    /// <summary>
    /// Whether what a charger reports is its state after the commands. The same value needs no reading after the last command, because all commands since
    /// the first one set it.
    /// </summary>
    /// <param name="reported">What the charger reports.</param>
    /// <param name="readAt">When the reading was requested.</param>
    /// <param name="reportingDelay">How old the state in a reading can be.</param>
    public bool IsAnsweredBy(T reported, DateTimeOffset readAt, TimeSpan reportingDelay)
    {
        // At the same time, it is not known which was first.
        var sentAt = reported.Equals(Value) ? FirstSentAt : LastSentAt;
        return readAt > sentAt && readAt - sentAt >= reportingDelay;
    }

    /// <summary>
    /// Takes times in the future back to now, after the clock was set back.
    /// </summary>
    public SentCommand<T> NotAfter(DateTimeOffset now) => this with { FirstSentAt = Earlier(FirstSentAt, now), LastSentAt = Earlier(LastSentAt, now) };

    private static DateTimeOffset Earlier(DateTimeOffset time, DateTimeOffset other) => time < other ? time : other;
}
