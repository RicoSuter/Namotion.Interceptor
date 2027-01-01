namespace HomeBlaze.History.Components;

/// <summary>Extensions of <see cref="HistoryChartKind"/>.</summary>
internal static class HistoryChartKindExtensions
{
    /// <summary>Gets whether the kind draws bars, which are <see cref="HistoryChartKind.Bar"/> and <see cref="HistoryChartKind.StackedBar"/>.</summary>
    public static bool IsBars(this HistoryChartKind kind) => kind is HistoryChartKind.Bar or HistoryChartKind.StackedBar;
}
