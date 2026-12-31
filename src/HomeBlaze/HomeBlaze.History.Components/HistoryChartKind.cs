namespace HomeBlaze.History.Components;

/// <summary>How a <see cref="HistoryChart"/> draws its lines.</summary>
public enum HistoryChartKind
{
    /// <summary>
    /// <see cref="Bar"/> when the bucket is not Raw and every recorded line shows a total per bucket, otherwise
    /// <see cref="Line"/>, see <see cref="HistoryChart.Kind"/>.
    /// </summary>
    Auto,

    /// <summary>A line for each series.</summary>
    Line,

    /// <summary>A line for each series, filled down to zero.</summary>
    Area,

    /// <summary>One bar per bucket for each series, side by side.</summary>
    Bar,

    /// <summary>One bar per bucket, with the series stacked on top of each other.</summary>
    StackedBar
}
