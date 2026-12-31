using System.Numerics;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.History.Components;

/// <summary>
/// One series of a <see cref="HistoryChart"/>: a number is a line, or a bar for the increase of a counter, and a boolean or
/// an enum is a state band.
/// </summary>
[ExcludeFromCreation]
[PageLayout]
[InterceptorSubject]
public partial class HistoryChartSeries : IConfigurable
{
    /// <summary>
    /// Path of the property whose history the series shows.
    /// </summary>
    [Configuration]
    [SubjectPath(ValueTypes = [typeof(INumber<>), typeof(bool), typeof(Enum)])]
    public partial string? Path { get; set; }

    /// <summary>
    /// The label in the legend. Defaults to the title the property declares, then to its name.
    /// </summary>
    [Configuration]
    public partial string? Label { get; set; }

    /// <summary>
    /// The CSS color of a line, for example "#E4572E", a word of letters such as a color name, or rgb(), rgba(), hsl()
    /// or hsla() with plain numbers. Defaults to the next color of the chart, which is also used for a value of another
    /// form. A word that the browser does not know as a color leaves the line without a color. A state band has one
    /// color per state and ignores it.
    /// </summary>
    [Configuration]
    public partial string? Color { get; set; }

    /// <summary>
    /// The aggregation of a line in place of the one of the chart, a name of
    /// <see cref="HomeBlaze.History.Abstractions.HistoryAggregations"/>, or Average for the time-weighted average. Null or
    /// empty for the one of the chart.
    /// A band ignores it.
    /// </summary>
    [Configuration]
    public partial string? Aggregation { get; set; }

    /// <summary>
    /// Whether a line or bar is drawn with the opposite sign, for example to draw the energy fed into the grid below the
    /// axis. The legend shows the value as recorded, without the opposite sign. A band ignores it.
    /// </summary>
    [Configuration]
    public partial bool Negate { get; set; }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
