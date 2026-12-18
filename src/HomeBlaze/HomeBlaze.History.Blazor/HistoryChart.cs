using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.History.Blazor;

/// <summary>
/// Shows the recorded history of numbers as lines, areas or bars, side by side or stacked, and of states as bands in one chart.
/// </summary>
[Category("Dashboard")]
[Description("Shows the recorded history of numbers as lines, areas or bars (side by side or stacked) and of states as bands")]
[DisplayName("History chart")]
[SubjectIcon("ShowChart")]
[PageLayout]
[InterceptorSubject]
public partial class HistoryChart : IConfigurable, ITitleProvider
{
    public HistoryChart()
    {
        Range = "24h";
        Bucket = "Auto";
        Kind = HistoryChartKind.Auto;
        Height = 300;
        RefreshInterval = HistoryRefreshThrottle.MinimumInterval;
        Series = [];
    }

    /// <summary>
    /// The time span that ends now: a whole number of minutes, hours or days up to 365 days, such as 30m, 48h or 7d, or 1y,
    /// see <see cref="PropertyHistoryChartModel.TryGetRange"/>. With a calendar bucket it starts at the start of a period, see
    /// <see cref="PropertyHistoryChartModel.GetWindowStart"/>.
    /// </summary>
    [Configuration]
    public partial string Range { get; set; }

    /// <summary>
    /// The interval one point of a line or one bar stands for, a short name of <see cref="PropertyHistoryChartModel.Periods"/>:
    /// Auto, Raw, a fixed size such as 5m, or a calendar period day, week or month in the time zone of the viewer. A fixed
    /// size must divide the range into at most <see cref="PropertyHistoryChartModel.MaxPoints"/> intervals.
    /// </summary>
    [Configuration]
    public partial string Bucket { get; set; }

    /// <summary>
    /// How the values in a bucket become one point of a line, a name of <see cref="HomeBlaze.History.Abstractions.HistoryAggregations"/>
    /// such as Maximum, or Average for the time-weighted average. Null or empty for the automatic choice: the first aggregation the property and the stores offer.
    /// Delta of a counter and Integral are totals per bucket, which <see cref="Kind"/> Auto draws as bars when every recorded line shows one. A band and a raw bucket ignore it.
    /// </summary>
    [Configuration]
    public partial string? Aggregation { get; set; }

    /// <summary>
    /// How the series are drawn: <see cref="HistoryChartKind.Auto"/> (the default), <see cref="HistoryChartKind.Line"/>,
    /// <see cref="HistoryChartKind.Area"/>, <see cref="HistoryChartKind.Bar"/> or <see cref="HistoryChartKind.StackedBar"/>.
    /// Auto draws bars when the bucket is not Raw and every recorded line shows a total per bucket, Delta of a counter or
    /// Integral of a property that offers it, also while no line is recorded, and lines otherwise. A bar kind needs the
    /// same, and fails otherwise.
    /// </summary>
    [Configuration]
    public partial HistoryChartKind Kind { get; set; }

    /// <summary>
    /// Whether the bars show their values. Only when <see cref="Kind"/> draws bars, also <see cref="HistoryChartKind.Auto"/>,
    /// and not with <see cref="Compact"/>.
    /// </summary>
    [Configuration]
    public partial bool ShowValues { get; set; }

    /// <summary>
    /// Whether the legend shows a value next to each series. A line whose bucket is not Raw and that asks for an aggregation
    /// other than Last, its own or the one of the chart, and does not fall back to Last, shows the value of its newest
    /// bucket, the current period so far, as recorded and in the unit of its points; every other series shows the current
    /// value of its property. Without it the
    /// legend shows the labels and notes only.
    /// </summary>
    [Configuration]
    public partial bool ShowLegendValues { get; set; }

    /// <summary>
    /// The value the value axis reaches down to at least, or null: the axis grows where a value, or the zero of bars and
    /// areas, lies below it, and never clips. In the unit of the drawn values before bars are scaled to a unit such as kW or
    /// kWh: the unit the property is recorded in, such as W or °C, the unit times hours with Integral, such as Wh for W, no
    /// unit with Count, and a percent from 0 to 100. Lines in percent reach down to 0 without it. Must be finite and below
    /// <see cref="AxisMaximum"/>, and not below 0 with side-by-side bars.
    /// </summary>
    [Configuration]
    public partial double? AxisMinimum { get; set; }

    /// <summary>
    /// The value the value axis reaches up to at least, or null: the axis grows where a value lies above it, and never
    /// clips. In the unit of <see cref="AxisMinimum"/>. Lines in percent reach up to 100 without it. Must be finite.
    /// </summary>
    [Configuration]
    public partial double? AxisMaximum { get; set; }

    /// <summary>
    /// The height of the lines in pixels, above 0. On a narrow screen the lines get lower to keep their proportions.
    /// </summary>
    [Configuration]
    public partial int Height { get; set; }

    /// <summary>
    /// The lowest the lines may get in pixels, or null to let them get as low as their proportions need. With it a chart in
    /// a narrow place, such as a grid cell, gets higher than half its width, up to <see cref="Height"/>. A minimum above
    /// <see cref="Height"/> is the height of the lines.
    /// </summary>
    [Configuration]
    public partial int? MinHeight { get; set; }

    /// <summary>
    /// How often the chart queries again at most while its values change. Less than a minute counts as a minute, a fixed
    /// bucket longer than the interval lengthens it to the bucket, and more than a day is an error.
    /// </summary>
    [Configuration]
    public partial TimeSpan RefreshInterval { get; set; }

    /// <summary>
    /// Whether the chart leaves out the labels of both axes, its grid lines and the tooltips of its lines, so its lines
    /// fill the whole width. For a small chart that opens the history dialog for the detail.
    /// </summary>
    [Configuration]
    public partial bool Compact { get; set; }

    /// <summary>
    /// The series of the chart. On a page one <c>Series</c> block each, in a configuration file a list.
    /// </summary>
    [Configuration, Slot("Series")]
    public partial HistoryChartSeries[] Series { get; set; }

    public string? Title => null;

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
