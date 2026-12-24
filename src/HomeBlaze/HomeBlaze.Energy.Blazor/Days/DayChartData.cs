using HomeBlaze.History.Blazor;

namespace HomeBlaze.Energy.Blazor.Days;

/// <summary>
/// A chart of a day.
/// </summary>
/// <param name="Title">What it shows, with its unit.</param>
/// <param name="Summary">What one sees in it, as a sentence for those who cannot see it.</param>
/// <param name="Data">The lines over the whole day, in kW or as a level.</param>
/// <param name="Maximum">The value that the axis reaches at least, so that all charts with the same unit have the same scale.</param>
internal sealed record DayChartData(string Title, string Summary, HistoryChartData Data, double Maximum);
