namespace HomeBlaze.History.Components.Shared;

/// <summary>
/// One constant-value run of a discrete property's history. <see cref="IsUnknown"/> means the value
/// of the span is not known: no store vouches for it, or no sample of its coverage session precedes
/// it. A null <see cref="Label"/> on a known span means the value was recorded as absent.
/// </summary>
public readonly record struct HistoryStateSegment(
    DateTimeOffset Start, DateTimeOffset End, string? Label, bool IsUnknown)
{
    public TimeSpan Duration => End - Start;
}
