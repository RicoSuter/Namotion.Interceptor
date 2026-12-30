using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.History.Abstractions;

namespace HomeBlaze.History.Components.Shared;

/// <summary>A number series.</summary>
/// <param name="Label">The name of the series.</param>
/// <param name="Color">The CSS color of the line, which the chart draws without a check: pass only a plain color such as "#E4572E", never a value from an untrusted source.</param>
/// <param name="Points">
/// The points in time order, as a history query returns them. A point without a finite
/// <see cref="HistoryPoint.Number"/> is a gap, where the chart interrupts the line.
/// </param>
public sealed record HistoryChartLine(string Label, string Color, IReadOnlyList<HistoryPoint> Points)
{
    /// <summary>
    /// Gets the unit of the points. Points in <see cref="StateUnit.Percent"/> are fractions that lines draw in percent, and
    /// bars name the unit and scale it within its family, for example to kWh.
    /// </summary>
    public StateUnit Unit { get; init; }

    /// <summary>
    /// Gets whether the points are drawn with the opposite sign, for example below the axis. The points of
    /// <see cref="Points"/> are as recorded.
    /// </summary>
    public bool IsNegated { get; init; }

    /// <summary>
    /// Gets the recorded share, below 1, of each bucket by its start that is drawn although it was recorded only partly, or
    /// null when there is none.
    /// </summary>
    public IReadOnlyDictionary<DateTimeOffset, double>? PartialShares { get; init; }

    internal bool IsPercent => Unit == StateUnit.Percent;

    /// <summary>Gets whether a point has a number, so that there is something to draw.</summary>
    internal bool HasNumber
    {
        get
        {
            for (var index = 0; index < Points.Count; index++)
            {
                if (TryGetNumber(Points[index], out _))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Gets the number of a point, or false when the point is a gap.</summary>
    internal static bool TryGetNumber(HistoryPoint point, out double number)
    {
        number = point.Number ?? double.NaN;
        return double.IsFinite(number);
    }

    /// <summary>Gets the number as it is drawn: with the opposite sign when <see cref="IsNegated"/>.</summary>
    internal double GetDrawnNumber(double number) => IsNegated ? -number : number;
}
