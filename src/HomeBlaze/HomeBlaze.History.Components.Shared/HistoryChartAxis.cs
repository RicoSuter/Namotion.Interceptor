using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.History.Abstractions;
using HomeBlaze.Services.Display;

namespace HomeBlaze.History.Components.Shared;

/// <summary>
/// The value axis of the lines of a history chart.
/// </summary>
/// <param name="Step">The whole number between two value labels.</param>
/// <param name="IncludesZero">Whether the axis reaches to zero.</param>
/// <param name="SuggestedMinimum">The value the axis reaches down to at least, below the lowest value, or null.</param>
/// <param name="SuggestedMaximum">The value the axis reaches at least, or null.</param>
internal readonly record struct HistoryChartValueAxis(int Step, bool IncludesZero, double? SuggestedMinimum, double? SuggestedMaximum);

/// <summary>
/// Spaces the labels of the axes of a history chart by the size it is drawn at.
/// </summary>
internal static class HistoryChartAxis
{
    /// <summary>The height one value label takes, in pixels.</summary>
    public const double PixelsPerValueLabel = 55;

    /// <summary>The width one time label takes, in pixels.</summary>
    public const double PixelsPerTimeLabel = 90;

    /// <summary>The most time labels a chart shows, however wide it is.</summary>
    public const int MaximumTimeLabelCount = 9;

    // The most decimals of a bar value, which keeps the format short for a bar that is a vanishing fraction of its unit.
    private const int MaximumBarDecimals = 12;

    /// <summary>The value a line in percent reaches at full scale.</summary>
    public const double FullPercent = 100;

    /// <summary>
    /// The least labels of a value axis that reaches below and above zero, however low the lines are: one below zero, one at
    /// zero and one above it.
    /// </summary>
    public const int ZeroCrossingLabelCount = 3;

    private const int LargestStep = 1_000_000_000;

    /// <summary>The round steps between two time labels, from the shortest to the longest.</summary>
    public static readonly IReadOnlyList<TimeSpan> TimeLabelSteps =
    [
        TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10),
        TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(1), TimeSpan.FromHours(2), TimeSpan.FromHours(3), TimeSpan.FromHours(4), TimeSpan.FromHours(6),
        TimeSpan.FromHours(12), TimeSpan.FromDays(1), TimeSpan.FromDays(2), TimeSpan.FromDays(3), TimeSpan.FromDays(7),
        TimeSpan.FromDays(14), TimeSpan.FromDays(30), TimeSpan.FromDays(60), TimeSpan.FromDays(91), TimeSpan.FromDays(182),
        TimeSpan.FromDays(365)
    ];

    /// <summary>
    /// Gets how many value labels fit into lines of the height: one per <see cref="PixelsPerValueLabel"/>, at least two.
    /// </summary>
    /// <param name="height">The height of the lines in pixels.</param>
    public static int GetValueLabelCount(double height) =>
        double.IsFinite(height) && height >= 2 * PixelsPerValueLabel ? (int)(height / PixelsPerValueLabel) : 2;

    /// <summary>
    /// Gets the value axis of lines whose values reach from <paramref name="minimum"/> to <paramref name="maximum"/>, grown
    /// to the requested range of <paramref name="axisMinimum"/> and <paramref name="axisMaximum"/> where it reaches further:
    /// the smallest step of 1, 2, 2.5 or 5 times a power of ten that needs no more labels than the height holds. A constant
    /// value gets an axis that reaches to zero, so its line is not drawn on the edge of a one-label axis, and an axis that
    /// reaches below and above zero may have <see cref="ZeroCrossingLabelCount"/> labels at any height. An end of the
    /// requested range beyond the values is <see cref="HistoryChartValueAxis.SuggestedMinimum"/> or
    /// <see cref="HistoryChartValueAxis.SuggestedMaximum"/>; a requested end that is not finite counts as none.
    /// </summary>
    /// <param name="minimum">The lowest value of the lines.</param>
    /// <param name="maximum">The highest value of the lines.</param>
    /// <param name="height">The height of the lines in pixels.</param>
    /// <param name="axisMinimum">The value the axis reaches down to at least, or null.</param>
    /// <param name="axisMaximum">The value the axis reaches up to at least, or null.</param>
    public static HistoryChartValueAxis GetValueAxis(
        double minimum, double maximum, double height, double? axisMinimum = null, double? axisMaximum = null)
    {
        if (!double.IsFinite(minimum) || !double.IsFinite(maximum))
        {
            return new HistoryChartValueAxis(1, false, null, null);
        }

        if (maximum < minimum)
        {
            (minimum, maximum) = (maximum, minimum);
        }

        double? suggestedMinimum = axisMinimum is { } lowest && double.IsFinite(lowest) && lowest < minimum ? lowest : null;
        double? suggestedMaximum = axisMaximum is { } highest && double.IsFinite(highest) && highest > maximum ? highest : null;
        minimum = suggestedMinimum ?? minimum;
        maximum = suggestedMaximum ?? maximum;

        var includesZero = false;
        if (minimum == maximum)
        {
            includesZero = true;
            minimum = Math.Min(minimum, 0);
            maximum = Math.Max(maximum, 0);
            if (minimum == maximum)
            {
                maximum = 1;
                suggestedMaximum = 1;
            }
        }

        var labelCount = GetValueLabelCount(height);
        if (minimum < 0 && maximum > 0)
        {
            labelCount = Math.Max(labelCount, ZeroCrossingLabelCount);
        }

        for (var magnitude = 1L; magnitude <= LargestStep; magnitude *= 10)
        {
            // 2.5 times the magnitude only from 25 on, because the chart takes a whole number as its step.
            var step = Fits(magnitude) ?? Fits(2 * magnitude) ?? (magnitude >= 10 ? Fits(magnitude / 2 * 5) : null) ?? Fits(5 * magnitude);
            if (step is not null)
            {
                return new HistoryChartValueAxis(step.Value, includesZero, suggestedMinimum, suggestedMaximum);
            }
        }

        // The chart doubles the step until its labels fit, so a range beyond the largest step still gets an axis.
        return new HistoryChartValueAxis(LargestStep, includesZero, suggestedMinimum, suggestedMaximum);

        int? Fits(long step) =>
            step <= int.MaxValue && Math.Ceiling(maximum / step) - Math.Floor(minimum / step) + 1 <= labelCount ? (int)step : null;
    }

    /// <summary>
    /// Converts a fraction to the percent a line draws: times <see cref="FullPercent"/>, rounded to 10 decimals so that
    /// the binary error of the multiplication does not show, for example 0.57 is 57 rather than 56.99999999999999.
    /// </summary>
    /// <param name="fraction">The recorded fraction.</param>
    public static double ToPercent(double fraction) => Math.Round(fraction * FullPercent, 10);

    /// <summary>
    /// Gets the value axis of lines in percent, whose values reach from <paramref name="minimum"/> to
    /// <paramref name="maximum"/>: from <paramref name="axisMinimum"/>, or 0 without it, to <paramref name="axisMaximum"/>,
    /// or <see cref="FullPercent"/> without it, and further only where the values leave that range.
    /// </summary>
    /// <param name="minimum">The lowest value of the lines in percent.</param>
    /// <param name="maximum">The highest value of the lines in percent.</param>
    /// <param name="height">The height of the lines in pixels.</param>
    /// <param name="axisMinimum">The percent the axis reaches down to at least, or null for 0.</param>
    /// <param name="axisMaximum">The percent the axis reaches up to at least, or null for <see cref="FullPercent"/>.</param>
    public static HistoryChartValueAxis GetPercentValueAxis(
        double minimum, double maximum, double height, double? axisMinimum = null, double? axisMaximum = null) =>
        axisMinimum is null
            ? GetValueAxis(Math.Min(minimum, 0), maximum, height, null, axisMaximum ?? FullPercent) with { IncludesZero = true }
            : GetValueAxis(minimum, maximum, height, axisMinimum, axisMaximum ?? FullPercent);

    /// <summary>
    /// Gets the value axis of lines, see <see cref="GetValueAxis"/>, or of lines in percent, see
    /// <see cref="GetPercentValueAxis"/>. An area is filled down or up to zero, so the axis of areas includes it.
    /// </summary>
    /// <param name="minimum">The lowest value of the lines.</param>
    /// <param name="maximum">The highest value of the lines.</param>
    /// <param name="height">The height of the lines in pixels.</param>
    /// <param name="isPercent">Whether every line is in percent.</param>
    /// <param name="isArea">Whether the lines are areas.</param>
    /// <param name="axisMinimum">The value the axis reaches down to at least, or null.</param>
    /// <param name="axisMaximum">The value the axis reaches up to at least, or null.</param>
    public static HistoryChartValueAxis GetLineValueAxis(
        double minimum, double maximum, double height, bool isPercent, bool isArea, double? axisMinimum, double? axisMaximum)
    {
        if (isArea)
        {
            minimum = Math.Min(minimum, 0);
            maximum = Math.Max(maximum, 0);
        }

        return isPercent
            ? GetPercentValueAxis(minimum, maximum, height, axisMinimum, axisMaximum)
            : GetValueAxis(minimum, maximum, height, axisMinimum, axisMaximum);
    }

    /// <summary>
    /// Gets how many time labels fit into lines of the width: one per <see cref="PixelsPerTimeLabel"/>, at least two
    /// and at most <see cref="MaximumTimeLabelCount"/>.
    /// </summary>
    /// <param name="width">The width of the lines in pixels.</param>
    public static int GetTimeLabelCount(double width) =>
        double.IsFinite(width) ? (int)Math.Clamp(width / PixelsPerTimeLabel, 2, MaximumTimeLabelCount) : 2;

    /// <summary>
    /// Gets the format of the time labels, which tells every label apart: seconds for a spacing under a minute, the
    /// month for a spacing of more than 30 days, the date for a spacing of whole days, the time of day for a range under
    /// a day, and the weekday with the time otherwise.
    /// </summary>
    /// <param name="range">The time span the lines show.</param>
    /// <param name="spacing">The time between two time labels.</param>
    public static string GetTimeLabelFormat(TimeSpan range, TimeSpan spacing) =>
        spacing < TimeSpan.FromMinutes(1) ? "HH:mm:ss" :
        spacing > TimeSpan.FromDays(30) ? "yyyy-MM" :
        spacing >= TimeSpan.FromDays(1) ? "MM-dd" :
        range < TimeSpan.FromDays(1) ? "HH:mm" :
        "ddd HH:mm";

    /// <summary>
    /// Gets the format after <paramref name="format"/> of <see cref="GetTimeLabelFormat"/> that tells more times apart, or
    /// null when there is none: the date before a time of day, and the year before a date.
    /// </summary>
    /// <param name="format">A format of <see cref="GetTimeLabelFormat"/> or of this method.</param>
    public static string? GetLongerTimeLabelFormat(string format) => format switch
    {
        "HH:mm" or "ddd HH:mm" => "MM-dd HH:mm",
        "HH:mm:ss" => "MM-dd HH:mm:ss",
        "MM-dd" => "yyyy-MM-dd",
        "MM-dd HH:mm" => "yyyy-MM-dd HH:mm",
        _ => null
    };

    /// <summary>
    /// Gets the time span the time labels are spaced for: from <paramref name="from"/> to <paramref name="to"/>, or from
    /// the start of the first bucket when a fixed bucket is longer than that, since its point sits at that start.
    /// </summary>
    /// <param name="from">The start of the queried window.</param>
    /// <param name="to">The end of the queried window.</param>
    /// <param name="bucket">The bucket of the query, or null for raw samples.</param>
    public static TimeSpan GetDrawnRange(DateTimeOffset from, DateTimeOffset to, HistoryBucket? bucket) =>
        bucket is { FixedSize: { } size } fixedBucket && size > to - from
            ? to - BucketAlignment.Start(from, fixedBucket)
            : to - from;

    /// <summary>
    /// Gets the time between two time labels: the smallest round step of <see cref="TimeLabelSteps"/> that splits the
    /// range into no more parts than the width holds labels, never shorter than a bucket under half the range. When
    /// that step leaves less than two parts, the largest step that still splits the range in two is taken, so a narrow
    /// chart keeps more than one label. With the label rounding of the chart the labels then fall on round times.
    /// </summary>
    /// <param name="range">The time span the lines show.</param>
    /// <param name="bucket">The interval one point stands for, or null for raw samples.</param>
    /// <param name="width">The width of the lines in pixels.</param>
    public static TimeSpan GetTimeLabelSpacing(TimeSpan range, TimeSpan? bucket, double width)
    {
        // A spacing of a bucket that long would leave the range with one label or none.
        var minimum = bucket is { } length && 2 * length < range ? length : TimeSpan.Zero;
        var spacing = range > TimeSpan.Zero ? range / (GetTimeLabelCount(width) - 1) : TimeSpan.Zero;
        TimeSpan? halving = null;
        foreach (var step in TimeLabelSteps)
        {
            if (step < minimum)
            {
                continue;
            }

            if (step >= spacing)
            {
                return range >= 2 * step ? step : halving ?? step;
            }

            if (range >= 2 * step)
            {
                halving = step;
            }
        }

        return halving ?? TimeLabelSteps[^1];
    }

    /// <summary>
    /// Gets the range stacked bars span: the highest sum of the positive values of a bucket over all series, which stack up
    /// from zero, and the lowest sum of the negative values, which stack down from zero. A zero counts as neither, and the
    /// range always includes zero. Every series needs one value per bucket, and without series there are no buckets.
    /// </summary>
    /// <param name="seriesValues">The values of each series from the bottom to the top, one value per bucket.</param>
    internal static (double Minimum, double Maximum) GetStackRange(IReadOnlyList<double[]> seriesValues)
    {
        var bucketCount = seriesValues.Count > 0 ? seriesValues[0].Length : 0;
        foreach (var values in seriesValues)
        {
            if (values.Length != bucketCount)
            {
                throw new ArgumentException("Every series needs one value per bucket.", nameof(seriesValues));
            }
        }

        var minimum = 0.0;
        var maximum = 0.0;
        for (var index = 0; index < bucketCount; index++)
        {
            var positive = 0.0;
            var negative = 0.0;
            foreach (var values in seriesValues)
            {
                var value = values[index];
                if (value > 0)
                {
                    positive += value;
                }
                else if (value < 0)
                {
                    negative += value;
                }
            }

            minimum = Math.Min(minimum, negative);
            maximum = Math.Max(maximum, positive);
        }

        return (minimum, maximum);
    }

    /// <summary>
    /// Gets the unit that bars whose values reach from <paramref name="minimum"/> to <paramref name="maximum"/> are labeled
    /// in, and the format of their values: the unit of the family of <paramref name="unit"/> in which the largest bar or
    /// stack, or the requested range of the axis where it reaches further, is at least 1, such as kWh for 1500 Wh, see
    /// <see cref="StateUnitExtensions.TryGetScaledUnit"/>. The format has two decimals, and more for bars below 1 in that
    /// unit, so the largest bar keeps three significant digits. A requested end that is not finite counts as none.
    /// </summary>
    /// <param name="unit">The unit of the values.</param>
    /// <param name="minimum">The lowest bar or stack, 0 or below.</param>
    /// <param name="maximum">The highest bar or stack, 0 or above.</param>
    /// <param name="axisMinimum">The value the axis reaches down to at least, in <paramref name="unit"/>, or null.</param>
    /// <param name="axisMaximum">The value the axis reaches up to at least, in <paramref name="unit"/>, or null.</param>
    /// <returns>The factor that converts a value in <paramref name="unit"/> to the unit of the labels, and the format of a value in that unit with its suffix.</returns>
    public static (double Factor, string Format) GetBarUnit(
        StateUnit unit, double minimum, double maximum, double? axisMinimum, double? axisMaximum)
    {
        var lowest = axisMinimum is { } requestedMinimum && double.IsFinite(requestedMinimum) ? Math.Min(minimum, requestedMinimum) : minimum;
        var highest = axisMaximum is { } requestedMaximum && double.IsFinite(requestedMaximum) ? Math.Max(maximum, requestedMaximum) : maximum;
        var magnitude = Math.Max(-lowest, highest);
        var factor = 1.0;
        var suffix = StateUnitExtensions.GetUnitSuffix(unit);
        if (magnitude < (double)decimal.MaxValue &&
            StateUnitExtensions.TryGetScaledUnit(unit, (decimal)magnitude, out var scaledSuffix, out var scaledFactor))
        {
            suffix = scaledSuffix;
            factor = (double)scaledFactor;
        }

        // A requested range can scale the unit beyond the bars, such as to kWh for bars of a few Wh, which two decimals
        // would all label 0.
        var barMagnitude = Math.Max(-minimum, maximum) * factor;
        var decimals = barMagnitude > 0 && double.IsFinite(barMagnitude)
            ? Math.Clamp(2 - (int)Math.Floor(Math.Log10(barMagnitude)), 2, MaximumBarDecimals)
            : 2;
        var number = decimals == 2 ? "0.##" : "0." + new string('#', decimals);
        return (factor, string.IsNullOrEmpty(suffix) ? number : $"{number} '{suffix}'");
    }
}
