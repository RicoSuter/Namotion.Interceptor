namespace HomeBlaze.History.Components.Shared;

/// <summary>
/// A state series. The chart gives each state a color, the same one in all bands of the chart.
/// </summary>
/// <param name="Label">The name of the series.</param>
/// <param name="Segments">
/// The constant-value runs in time order. They fill the window without a gap, so a span without a known value is a segment
/// with <see cref="HistoryStateSegment.IsUnknown"/>.
/// </param>
public sealed record HistoryChartBand(string Label, IReadOnlyList<HistoryStateSegment> Segments);
