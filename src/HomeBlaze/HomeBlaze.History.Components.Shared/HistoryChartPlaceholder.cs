namespace HomeBlaze.History.Components.Shared;

/// <summary>What a history chart view reserves room for until it has data, see <see cref="HistoryChartView.Placeholder"/>.</summary>
/// <param name="HasLines">Whether the data will have lines.</param>
/// <param name="BandCount">The number of bands the data will have.</param>
public readonly record struct HistoryChartPlaceholder(bool HasLines, int BandCount)
{
    /// <summary>Gets whether the lines will be drawn as bars, see <see cref="HistoryChartData.IsBars"/>.</summary>
    public bool IsBars { get; init; }
}
