namespace HomeBlaze.History.Components.Shared;

/// <summary>A state of the legend and its CSS fill.</summary>
/// <param name="Label">The text of the state.</param>
/// <param name="Fill">The CSS fill of the state, a color or a gradient.</param>
internal readonly record struct HistoryChartLegendEntry(string Label, string Fill);
