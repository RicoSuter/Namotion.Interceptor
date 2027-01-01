using System.Globalization;
using System.Text.RegularExpressions;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.History.Abstractions;
using HomeBlaze.History.Components.Shared;
using HomeBlaze.Services;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services.Display;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.History.Components;

/// <summary>How a series of a <see cref="HistoryChart"/> is drawn.</summary>
internal enum HistoryChartSeriesKind
{
    /// <summary>The path leads nowhere.</summary>
    Missing,

    /// <summary>A number, drawn as a line.</summary>
    Line,

    /// <summary>A state, drawn as a band.</summary>
    Band,

    /// <summary>A recorded value that is neither a number nor a state, which a chart cannot draw.</summary>
    NotChartable
}

/// <summary>
/// A series of a <see cref="HistoryChart"/> with the property its path leads to.
/// </summary>
/// <param name="Label">The label in the legend.</param>
/// <param name="Color">The color the series asks for as written, or null. Not checked, see <see cref="HistoryChartSeriesResolver.AssignLineColors"/>.</param>
/// <param name="Property">The property, or null when the path leads nowhere.</param>
/// <param name="Kind">How the series is drawn.</param>
/// <param name="Unit">The unit of the property.</param>
/// <param name="HasHistory">Whether the property is recorded.</param>
/// <param name="IsCumulative">Whether the property is a counter that only grows.</param>
/// <param name="Aggregation">The aggregation the series asks for as written, its own or else the one of the chart, or null or empty for the automatic choice.</param>
/// <param name="IsNegated">Whether a line or bar is drawn with the opposite sign.</param>
internal sealed record HistoryChartSeriesInfo(
    string Label,
    string? Color,
    RegisteredSubjectProperty? Property,
    HistoryChartSeriesKind Kind,
    StateUnit Unit,
    bool HasHistory,
    bool IsCumulative,
    string? Aggregation = null,
    bool IsNegated = false)
{
    /// <summary>Gets what the legend says about a series that has no history to show, or null.</summary>
    public string? Note =>
        Kind == HistoryChartSeriesKind.Missing ? "not found" :
        Kind == HistoryChartSeriesKind.NotChartable ? "not chartable" :
        HasHistory ? null : "no history recorded";
}

/// <summary>
/// The arguments of a series of a <see cref="HistoryChart"/> as written.
/// </summary>
internal readonly record struct HistoryChartSeriesConfiguration(
    string? Path, string? Label, string? Color, string? Aggregation, bool Negate = false)
{
    /// <summary>Reads the arguments of a series, so a component that calls it in its render renders again when one changes.</summary>
    public static HistoryChartSeriesConfiguration Read(HistoryChartSeries series) =>
        new(series.Path, series.Label, series.Color, series.Aggregation, series.Negate);
}

/// <summary>
/// Resolves and checks the series of a <see cref="HistoryChart"/>.
/// </summary>
internal static partial class HistoryChartSeriesResolver
{
    private static readonly string AggregationChoices = string.Join(", ", HistoryAggregations.All.SelectMany(aggregation =>
        aggregation == HistoryAggregations.TimeWeightedAverage
            ? new[] { aggregation, PropertyHistoryChartModel.AverageAlias }
            : new[] { aggregation }));

    /// <summary>
    /// Resolves the path of every series relative to the series. A property the viewer may not read, or whose history it may
    /// not read, is missing, as a path that leads nowhere is.
    /// </summary>
    /// <param name="resolver">The path resolver.</param>
    /// <param name="series">The series of the chart.</param>
    /// <param name="configurations">The arguments of each series, read with <see cref="HistoryChartSeriesConfiguration.Read"/>.</param>
    /// <param name="chartAggregation">The aggregation of the chart as written.</param>
    /// <param name="permissions">The permissions of the viewer of the chart.</param>
    public static IReadOnlyList<HistoryChartSeriesInfo> Resolve(
        SubjectPathResolver resolver,
        IReadOnlyList<HistoryChartSeries> series,
        IReadOnlyList<HistoryChartSeriesConfiguration> configurations,
        string? chartAggregation,
        IUserPermissions permissions)
    {
        var result = new HistoryChartSeriesInfo[series.Count];
        for (var index = 0; index < result.Length; index++)
        {
            var (path, label, color, aggregation, negate) = configurations[index];
            var property = ResolveProperty(resolver, series[index], path, permissions);
            var metadata = property?.TryGetStateMetadata();
            var hasHistory = property?.HasHistory() ?? false;
            var kind =
                property is null ? HistoryChartSeriesKind.Missing :
                hasHistory && HistoryEligibility.IsRecordedAsJson(property.Type) ? HistoryChartSeriesKind.NotChartable :
                PropertyHistoryChartModel.IsDiscrete(property.Type, metadata?.IsDiscrete ?? false) ? HistoryChartSeriesKind.Band :
                HistoryChartSeriesKind.Line;

            result[index] = new HistoryChartSeriesInfo(
                GetLabel(label, metadata, property, path),
                color,
                property,
                kind,
                metadata?.Unit ?? StateUnit.Default,
                hasHistory,
                metadata?.IsCumulative ?? false,
                string.IsNullOrEmpty(aggregation) ? chartAggregation : aggregation,
                negate);
        }

        return result;
    }

    /// <summary>
    /// Gets the kind a chart draws: <paramref name="kind"/> itself, except that <see cref="HistoryChartKind.Auto"/> becomes
    /// <see cref="HistoryChartKind.Bar"/> when <paramref name="bucket"/> is known and not Raw and every recorded line shows a
    /// total per bucket (<see cref="PropertyHistoryChartModel.IsTotalOffered"/>), also when there is no recorded line, and
    /// <see cref="HistoryChartKind.Line"/> otherwise. Bands do not count.
    /// </summary>
    /// <param name="kind">The kind of the chart as written.</param>
    /// <param name="bucket">The bucket of the chart as written.</param>
    /// <param name="series">The resolved series of the chart.</param>
    public static HistoryChartKind ResolveKind(HistoryChartKind kind, string? bucket, IReadOnlyList<HistoryChartSeriesInfo> series)
    {
        if (kind != HistoryChartKind.Auto)
        {
            return kind;
        }

        // Bars also without a recorded line, so a series that is not loaded yet or not recorded does not switch the kind.
        return PropertyHistoryChartModel.TryGetPeriod(bucket, out var period) && !period.IsRaw &&
            FindLineWithoutTotal(series) is null
            ? HistoryChartKind.Bar
            : HistoryChartKind.Line;
    }

    /// <summary>
    /// Gets the widget argument error of a chart, or null: an unknown range, bucket, aggregation or kind, a fixed bucket that
    /// divides the range into <see cref="PropertyHistoryChartModel.MaxPoints"/> intervals or more, a height that is
    /// not positive, a refresh interval above <see cref="HistoryRefreshThrottle.MaximumInterval"/>, or a recorded line
    /// whose unit differs from that of the first recorded line. A line that counts samples has no unit, and the integral of a
    /// line has the hour-based unit, such as Wh for W, see <see cref="PropertyHistoryChartModel.GetPointUnit"/>. An aggregation
    /// that the property or the stores do not offer is no error, see <see cref="GetAggregationNote"/>. A bar kind needs a
    /// bucket other than Raw and every recorded line on a total, see <see cref="PropertyHistoryChartModel.IsTotalOffered"/>,
    /// and ShowValues needs a kind that draws bars, see <see cref="ResolveKind"/>, and no Compact chart. An axis minimum or
    /// maximum must be finite, the minimum below the maximum, and the minimum not below 0 when the chart draws side-by-side bars.
    /// </summary>
    public static string? FindArgumentError(
        string? range,
        string? bucket,
        string? aggregation,
        int height,
        TimeSpan refreshInterval,
        HistoryChartKind kind,
        bool showValues,
        bool isCompact,
        double? axisMinimum,
        double? axisMaximum,
        IReadOnlyList<HistoryChartSeriesInfo> series)
    {
        if (!PropertyHistoryChartModel.TryGetRange(range, out var rangeSpan))
        {
            return $"Unknown range '{range}': use a number of minutes, hours or days up to 365d, such as 30m, 48h or 7d";
        }

        if (!PropertyHistoryChartModel.TryGetPeriod(bucket, out var period))
        {
            var choices = string.Join(", ", PropertyHistoryChartModel.Periods.Select(period => period.ShortName));
            return $"Unknown bucket '{bucket}': use one of {choices}";
        }

        // A calendar bucket is at least 23 hours long, which divides the longest range into far fewer intervals.
        if (period.Bucket is { } size && !PropertyHistoryChartModel.FitsMaxPoints(rangeSpan, size))
        {
            var smallest = PropertyHistoryChartModel.Periods.First(candidate =>
                candidate.Bucket is { } candidateSize && PropertyHistoryChartModel.FitsMaxPoints(rangeSpan, candidateSize));
            return $"Bucket '{bucket}' is too small for range '{range}': use {smallest.ShortName} or more, or Auto";
        }

        if (height <= 0)
        {
            return $"Height must be above 0: {height}";
        }

        if (refreshInterval > HistoryRefreshThrottle.MaximumInterval)
        {
            return $"RefreshInterval '{refreshInterval.ToString("c", CultureInfo.InvariantCulture)}' is too long: " +
                $"use at most {HistoryRefreshThrottle.MaximumInterval.ToString("c", CultureInfo.InvariantCulture)}";
        }

        if (axisMinimum is { } minimum && !double.IsFinite(minimum))
        {
            return $"AxisMinimum must be a finite number: {FormatNumber(minimum)}";
        }

        if (axisMaximum is { } maximum && !double.IsFinite(maximum))
        {
            return $"AxisMaximum must be a finite number: {FormatNumber(maximum)}";
        }

        if (axisMinimum >= axisMaximum)
        {
            return $"AxisMinimum {FormatNumber(axisMinimum!.Value)} must be below AxisMaximum {FormatNumber(axisMaximum!.Value)}";
        }

        if (!string.IsNullOrEmpty(aggregation) && !PropertyHistoryChartModel.TryGetAggregation(aggregation, out _))
        {
            return $"Unknown aggregation '{aggregation}': use one of {AggregationChoices}";
        }

        // The chart's own is checked above, so an unknown aggregation of a series is the series' own.
        foreach (var entry in series)
        {
            if (!string.IsNullOrEmpty(entry.Aggregation) && !PropertyHistoryChartModel.TryGetAggregation(entry.Aggregation, out _))
            {
                return $"Unknown aggregation '{entry.Aggregation}' of series '{entry.Label}': use one of {AggregationChoices}";
            }
        }

        if (!Enum.IsDefined(kind))
        {
            return $"Unknown kind '{kind}': use one of {string.Join(", ", Enum.GetNames<HistoryChartKind>())}";
        }

        if (showValues && !ResolveKind(kind, bucket, series).IsBars())
        {
            return kind == HistoryChartKind.Auto
                ? "ShowValues needs bars, and Kind=Auto draws lines: use Delta for a counter or Integral for a power on every line, and a bucket other than Raw"
                : $"ShowValues needs Kind=Bar or Kind=StackedBar, not Kind={kind}";
        }

        if (showValues && isCompact)
        {
            return "ShowValues does not apply to a Compact chart, which leaves out all numbers";
        }

        if (kind.IsBars())
        {
            if (period.IsRaw)
            {
                return $"Kind '{kind}' needs a bucket other than Raw: use Auto, a size or a calendar period, or Kind=Line";
            }

            if (FindLineWithoutTotal(series) is { } entry)
            {
                var shown = PropertyHistoryChartModel.TryGetAggregation(entry.Aggregation, out var name)
                    ? PropertyHistoryChartModel.GetAggregationLabel(name)
                    : "the automatic aggregation";
                return $"Series '{entry.Label}' shows {shown}, which Kind '{kind}' cannot draw: " +
                    "use Delta for a counter or Integral for a power, or Kind=Line";
            }
        }

        // MudChart reaches down only to the lowest bar, and an invisible series that would reach further takes the room of a bar.
        if (axisMinimum < 0 && ResolveKind(kind, bucket, series) == HistoryChartKind.Bar)
        {
            return kind == HistoryChartKind.Auto
                ? "AxisMinimum below 0 does not apply to side-by-side bars, which Kind=Auto draws here: use Kind=StackedBar or an AxisMinimum of 0 or more"
                : "AxisMinimum below 0 does not apply to Kind=Bar, whose axis reaches down only to its lowest bar: use Kind=StackedBar or an AxisMinimum of 0 or more";
        }

        HistoryChartSeriesInfo? first = null;
        var firstUnit = StateUnit.Default;
        var firstIsCount = false;
        foreach (var entry in series)
        {
            if (entry.Kind != HistoryChartSeriesKind.Line || !entry.HasHistory)
            {
                continue;
            }

            // Every line offers Count, so a line that asks for it draws a count of samples, except in a raw query. An
            // Integral the property does not offer falls back to the automatic aggregation, which keeps the unit; that
            // stores without Integral fall back too is not known here, and the history stores of HomeBlaze offer it.
            var requested = !period.IsRaw && PropertyHistoryChartModel.TryGetAggregation(entry.Aggregation, out var name) &&
                (name != HistoryAggregations.Integral || PropertyHistoryChartModel.IsIntegralOffered(entry.IsCumulative, entry.Unit))
                ? name
                : HistoryAggregations.Last;
            var isCount = requested == HistoryAggregations.Count;
            var unit = PropertyHistoryChartModel.GetPointUnit(entry.Unit, requested);
            if (first is null)
            {
                first = entry;
                firstUnit = unit;
                firstIsCount = isCount;
            }
            else if (unit != firstUnit)
            {
                return $"Series '{entry.Label}' ({DescribeUnit(unit, isCount)}) has another unit than " +
                    $"'{first.Label}' ({DescribeUnit(firstUnit, firstIsCount)}): show it in a second chart";
            }
        }

        return null;
    }

    /// <summary>
    /// Reads the current value of every series into <paramref name="values"/>, which holds one entry per series, and
    /// returns whether one differs from the value it held, compared with <see cref="object.Equals(object, object)"/>.
    /// A series that leads nowhere holds null.
    /// </summary>
    public static bool UpdateValues(IReadOnlyList<HistoryChartSeriesInfo> series, object?[] values)
    {
        var isChanged = false;
        for (var index = 0; index < values.Length; index++)
        {
            var value = series[index].Property?.GetValue();
            if (!Equals(value, values[index]))
            {
                values[index] = value;
                isChanged = true;
            }
        }

        return isChanged;
    }

    /// <summary>
    /// Gets the color of every recorded line, in series order: its own when <see cref="IsPlainColor"/> accepts it,
    /// otherwise the next color of <see cref="HistoryChartPalette.GetLineColor"/> by its position among the recorded lines.
    /// Null for everything else.
    /// </summary>
    public static string?[] AssignLineColors(IReadOnlyList<HistoryChartSeriesInfo> series)
    {
        var colors = new string?[series.Count];
        var lineIndex = 0;
        for (var index = 0; index < series.Count; index++)
        {
            var entry = series[index];
            if (entry.Kind != HistoryChartSeriesKind.Line || !entry.HasHistory)
            {
                continue;
            }

            colors[index] = entry.Color is { } color && IsPlainColor(color) ? color : HistoryChartPalette.GetLineColor(lineIndex);
            lineIndex++;
        }

        return colors;
    }

    /// <summary>
    /// Gets whether <paramref name="color"/> is a plain CSS color that is safe to write into a style: "#" with 3, 4, 6
    /// or 8 hex digits, a name of ASCII letters, or rgb(), rgba(), hsl() or hsla() with only digits, ".", ",", "%",
    /// spaces and "/" inside the parentheses.
    /// </summary>
    private static bool IsPlainColor(string color) => PlainColorRegex().IsMatch(color);

    /// <summary>
    /// Gets the index of the first recorded line, the series a click on the lines shows the history of, or -1.
    /// </summary>
    public static int FindFirstRecordedLine(IReadOnlyList<HistoryChartSeriesInfo> series)
    {
        for (var index = 0; index < series.Count; index++)
        {
            if (series[index] is { Kind: HistoryChartSeriesKind.Line, HasHistory: true })
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>
    /// Chooses the aggregation of a series: for a line the <paramref name="requested"/> one when the history dialog
    /// offers it for the property, otherwise the first that the dialog offers, which is the time-weighted average when
    /// a store supports it and the last value for a counter; the last value for a raw query,
    /// and for a band, which is always queried raw.
    /// </summary>
    public static string ChooseAggregation(
        Type propertyType,
        bool isBand,
        bool isCumulative,
        StateUnit unit,
        bool isRaw,
        IReadOnlySet<string> storeAggregations,
        string? requested = null)
    {
        if (isRaw || isBand)
        {
            return HistoryAggregations.Last;
        }

        var offered = PropertyHistoryChartModel.GateAggregations(
            HistoryColumns.GetValueColumnFor(propertyType), isCumulative, unit, storeAggregations);
        return PropertyHistoryChartModel.SelectAggregation(offered, requested);
    }

    /// <summary>
    /// Gets what the legend says about a line that shows another aggregation than the one it asks for, because the
    /// property or the stores do not offer it, or null. A band and a raw query use no aggregation.
    /// </summary>
    /// <param name="series">The series.</param>
    /// <param name="isRaw">Whether the lines are queried as raw samples.</param>
    /// <param name="chosen">The aggregation <see cref="ChooseAggregation"/> chose for the series.</param>
    public static string? GetAggregationNote(HistoryChartSeriesInfo series, bool isRaw, string chosen)
    {
        if (series.Kind != HistoryChartSeriesKind.Line || isRaw ||
            !PropertyHistoryChartModel.TryGetAggregation(series.Aggregation, out var requested) || requested == chosen)
        {
            return null;
        }

        return $"{PropertyHistoryChartModel.GetAggregationLabel(requested)} not available, " +
            $"shows {PropertyHistoryChartModel.GetAggregationLabel(chosen)}";
    }

    /// <summary>The text of a legend value that is not known, such as the newest bucket before the query returned.</summary>
    internal const string MissingValue = "–";

    /// <summary>
    /// Gets whether the legend shows the newest bucket of a series in place of its live value, as far as it is known before
    /// the query chose the aggregation: a recorded line of bucketed lines that asks for an aggregation other than
    /// <see cref="HistoryAggregations.Last"/>. See <see cref="ShowsNewestBucket"/> for the answer after the query.
    /// </summary>
    /// <param name="series">The series.</param>
    /// <param name="isRaw">Whether the lines are queried as raw samples.</param>
    public static bool RequestsNewestBucket(HistoryChartSeriesInfo series, bool isRaw) =>
        series is { Kind: HistoryChartSeriesKind.Line, HasHistory: true } && !isRaw &&
        PropertyHistoryChartModel.TryGetAggregation(series.Aggregation, out var requested) &&
        requested != HistoryAggregations.Last;

    /// <summary>
    /// Gets whether the legend shows the newest bucket of a series in place of its live value: the series
    /// <see cref="RequestsNewestBucket"/>, and the <paramref name="chosen"/> aggregation, which differs from the requested
    /// one when the property or the stores do not offer it, is not <see cref="HistoryAggregations.Last"/> either.
    /// </summary>
    /// <param name="series">The series.</param>
    /// <param name="isRaw">Whether the lines are queried as raw samples.</param>
    /// <param name="chosen">The aggregation <see cref="ChooseAggregation"/> chose for the series.</param>
    public static bool ShowsNewestBucket(HistoryChartSeriesInfo series, bool isRaw, string chosen) =>
        RequestsNewestBucket(series, isRaw) && chosen != HistoryAggregations.Last;

    /// <summary>
    /// Formats the value of a bucket for the legend as the value of a property in the unit of the points of
    /// <paramref name="aggregation"/> is shown, see <see cref="PropertyHistoryChartModel.GetPointUnit"/>: for example 12.5 kWh
    /// for 12500 of an integral of W, and a count without a unit. <see cref="MissingValue"/> for null and a value that is not finite.
    /// </summary>
    /// <param name="value">The value as recorded.</param>
    /// <param name="unit">The unit of the property.</param>
    /// <param name="aggregation">The aggregation of the value.</param>
    public static string FormatBucketValue(double? value, StateUnit unit, string aggregation)
    {
        if (value is not { } number || !double.IsFinite(number))
        {
            return MissingValue;
        }

        var pointUnit = PropertyHistoryChartModel.GetPointUnit(unit, aggregation);
        if (pointUnit == StateUnit.Default || Math.Abs(number) >= (double)decimal.MaxValue / 100)
        {
            return StateUnitExtensions.FormatDisplayValue(number);
        }

        var decimalValue = (decimal)number;
        return pointUnit switch
        {
            StateUnit.Percent => StateUnitExtensions.FormatPercent(decimalValue),
            StateUnit.Currency => decimalValue.ToString("C", CultureInfo.CurrentCulture),
            _ => StateUnitExtensions.FormatWithUnit(decimalValue, pointUnit)
        };
    }

    /// <summary>
    /// Gets what the legend says about how the query shows a series: the note of <see cref="GetAggregationNote"/>, and
    /// that the oldest points are not shown when the query cut the series to <see cref="PropertyHistoryChartModel.MaxPoints"/>.
    /// Null when there is nothing to say.
    /// </summary>
    /// <param name="aggregationNote">The note of <see cref="GetAggregationNote"/>, or null.</param>
    /// <param name="isTruncated">Whether the query cut the series.</param>
    /// <param name="isRaw">Whether the series was queried as raw samples, as a band always is.</param>
    public static string? GetQueryNote(string? aggregationNote, bool isTruncated, bool isRaw)
    {
        if (!isTruncated)
        {
            return aggregationNote;
        }

        var truncationNote = isRaw ? "oldest samples not shown" : "oldest intervals not shown";
        return aggregationNote is null ? truncationNote : $"{aggregationNote}; {truncationNote}";
    }

    /// <summary>
    /// Gets the selections the history dialog of a series opens with: the range of the chart, and for a line also its
    /// bucket and the aggregation it asks for, which the dialog gates like <see cref="ChooseAggregation"/>. A band keeps
    /// the state timeline of the dialog.
    /// </summary>
    /// <param name="series">The series.</param>
    /// <param name="range">The range of the chart as written.</param>
    /// <param name="bucket">The bucket of the chart as written.</param>
    public static PropertyHistoryDialogSettings GetDialogSettings(HistoryChartSeriesInfo series, string? range, string? bucket)
    {
        TimeSpan? span = PropertyHistoryChartModel.TryGetRange(range, out var rangeSpan) ? rangeSpan : null;
        if (series.Kind != HistoryChartSeriesKind.Line)
        {
            return new PropertyHistoryDialogSettings(span);
        }

        PropertyHistoryChartModel.ChartPeriod? period = PropertyHistoryChartModel.TryGetPeriod(bucket, out var chartPeriod) ? chartPeriod : null;
        return new PropertyHistoryDialogSettings(span, period, string.IsNullOrEmpty(series.Aggregation) ? null : series.Aggregation);
    }

    // The first recorded line that shows no total per bucket, or null.
    private static HistoryChartSeriesInfo? FindLineWithoutTotal(IReadOnlyList<HistoryChartSeriesInfo> series)
    {
        foreach (var entry in series)
        {
            if (entry.Kind != HistoryChartSeriesKind.Line || !entry.HasHistory)
            {
                continue;
            }

            if (!PropertyHistoryChartModel.TryGetAggregation(entry.Aggregation, out var name) ||
                !PropertyHistoryChartModel.IsTotalOffered(name, entry.IsCumulative, entry.Unit))
            {
                return entry;
            }
        }

        return null;
    }

    // Same order as GetDisplayName, reusing the metadata that Resolve already looked up.
    private static string GetLabel(string? label, StateMetadata? metadata, RegisteredSubjectProperty? property, string? path)
    {
        if (!string.IsNullOrEmpty(label))
        {
            return label;
        }

        if (property is null)
        {
            return path ?? string.Empty;
        }

        return !string.IsNullOrEmpty(metadata?.Title) ? metadata.Title : property.Name;
    }

    [GeneratedRegex(@"^(?:#(?:[0-9a-fA-F]{3,4}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})|[a-zA-Z]+|(?:rgba?|hsla?)\([0-9., %/]*\))\z", RegexOptions.CultureInvariant)]
    private static partial Regex PlainColorRegex();

    private static string FormatNumber(double value) => value.ToString(CultureInfo.InvariantCulture);

    private static string DescribeUnit(StateUnit unit, bool isCount) =>
        isCount ? "count" : StateUnitExtensions.GetUnitSuffix(unit) ?? "no unit";

    // The path is written by the author of a page, and a malformed one must not take the page down.
    private static RegisteredSubjectProperty? ResolveProperty(SubjectPathResolver resolver, HistoryChartSeries series, string? path, IUserPermissions permissions)
    {
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        try
        {
            var property = resolver.ResolveReadableProperty(path, series, permissions);
            return property is not null && permissions.CanReadHistory(property) ? property : null;
        }
        catch
        {
            return null;
        }
    }
}
