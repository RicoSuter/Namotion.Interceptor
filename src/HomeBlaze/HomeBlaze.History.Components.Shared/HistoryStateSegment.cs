namespace HomeBlaze.History.Components.Shared;

/// <summary>A span of a <see cref="HistoryChartBand"/> with one state.</summary>
/// <param name="Start">The start of the span.</param>
/// <param name="End">The end of the span, where the next one starts.</param>
/// <param name="Label">The state, or null when the value was recorded as absent.</param>
public readonly record struct HistoryStateSegment(DateTimeOffset Start, DateTimeOffset End, string? Label)
{
    /// <summary>Gets whether the state is not known, for example because nothing was recorded. The label is ignored then.</summary>
    public bool IsUnknown { get; init; }

    public TimeSpan Duration => End - Start;
}
