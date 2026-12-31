namespace HomeBlaze.History.Components;

/// <summary>
/// The selections the history dialog opens with. A null member keeps the default of the dialog.
/// </summary>
/// <param name="Range">The time span that ends now, one of the presets of the dialog: 1 hour, 6 hours, 24 hours, 7 days, 30 days, 90 days or a year of 365 days. Another span selects the shortest preset at least as long, or the year for a longer span.</param>
/// <param name="Period">The period, one of <see cref="PropertyHistoryChartModel.Periods"/>, selected unless it divides the selected range into too many buckets.</param>
/// <param name="Aggregation">The aggregation, selected when the dialog offers it for the property.</param>
public sealed record PropertyHistoryDialogSettings(
    TimeSpan? Range = null,
    PropertyHistoryChartModel.ChartPeriod? Period = null,
    string? Aggregation = null);
