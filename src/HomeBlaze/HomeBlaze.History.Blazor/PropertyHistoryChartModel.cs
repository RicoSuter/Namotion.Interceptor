using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.History.Abstractions;

namespace HomeBlaze.History.Blazor;

/// <summary>
/// Pure presentation logic for history charts (the property history dialog and the history chart widget):
/// range presets, auto bucket selection, aggregation gating, state segments and gap-run splitting. No
/// MudBlazor or graph dependency, so it is fully unit-testable.
/// </summary>
public static class PropertyHistoryChartModel
{
    /// <summary>
    /// The most points a chart query asks for. <see cref="AutoBucket"/> sizes against this as well, so the
    /// two cannot disagree: a bucket chosen without knowing the cap can divide the range into more intervals
    /// than the query will ever return, which the chart then reports as truncated history.
    /// </summary>
    public const int MaxPoints = 1000;

    /// <summary>
    /// The least share of a bucket that a total (<see cref="HistoryAggregations.Count"/>, <see cref="HistoryAggregations.Sum"/>
    /// or <see cref="HistoryAggregations.Integral"/>) must have been recorded for to be drawn, see <see cref="HidePartialTotals"/>.
    /// </summary>
    internal const double MinimumRecordedShare = 0.99;

    // The aggregations of a number that is no counter, in display order.
    private static readonly ImmutableArray<string> NumberAggregations =
        HistoryAggregations.All.Remove(HistoryAggregations.Delta);

    // The aggregations of a cumulative counter, in display order: the last value first, so a chart without an
    // aggregation draws the reading of the counter.
    private static readonly string[] CounterAggregations =
    [
        HistoryAggregations.Last, HistoryAggregations.First, HistoryAggregations.Minimum, HistoryAggregations.Maximum,
        HistoryAggregations.Count, HistoryAggregations.Delta
    ];

    private static readonly string[] DiscreteAggregations =
        [HistoryAggregations.Last, HistoryAggregations.First, HistoryAggregations.Count];

    // "Nice" bucket sizes in ascending order; auto-bucket picks the smallest >= range/200.
    private static readonly TimeSpan[] Ladder =
    {
        TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10),
        TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(1), TimeSpan.FromHours(2), TimeSpan.FromHours(6), TimeSpan.FromHours(12),
        TimeSpan.FromDays(1), TimeSpan.FromDays(7), TimeSpan.FromDays(30)
    };

    /// <summary>
    /// A user-selectable aggregation period for the chart. <see cref="IsAuto"/> entries compute their bucket from the
    /// current range (so they have no fixed <see cref="Bucket"/>); a <see cref="CalendarUnit"/> entry is a calendar
    /// period in the time zone of the viewer; any other entry without a <see cref="Bucket"/> means a raw query
    /// (individual samples, no aggregation). <see cref="ShortName"/> is the name a page writes.
    /// </summary>
    public readonly record struct ChartPeriod(
        string ShortName, string Label, TimeSpan? Bucket, bool IsAuto, HistoryCalendarUnit? CalendarUnit = null)
    {
        /// <summary>Gets whether the period asks for raw samples.</summary>
        public bool IsRaw => !IsAuto && Bucket is null && CalendarUnit is null;
    }

    /// <summary>
    /// The selectable periods in display order: Auto (range-derived bucket), None (raw samples), then fixed bucket sizes.
    /// </summary>
    public static readonly IReadOnlyList<ChartPeriod> Periods = new[]
    {
        new ChartPeriod("Auto", "Auto", null, IsAuto: true),
        new ChartPeriod("Raw", "None (raw samples)", null, IsAuto: false),
        new ChartPeriod("1s", "1s", TimeSpan.FromSeconds(1), IsAuto: false),
        new ChartPeriod("10s", "10s", TimeSpan.FromSeconds(10), IsAuto: false),
        new ChartPeriod("60s", "60s", TimeSpan.FromSeconds(60), IsAuto: false),
        new ChartPeriod("5m", "5m", TimeSpan.FromMinutes(5), IsAuto: false),
        new ChartPeriod("10m", "10m", TimeSpan.FromMinutes(10), IsAuto: false),
        new ChartPeriod("15m", "15m", TimeSpan.FromMinutes(15), IsAuto: false),
        new ChartPeriod("1h", "1h", TimeSpan.FromHours(1), IsAuto: false),
        new ChartPeriod("4h", "4h", TimeSpan.FromHours(4), IsAuto: false),
        new ChartPeriod("6h", "6h", TimeSpan.FromHours(6), IsAuto: false),
        new ChartPeriod("12h", "12h", TimeSpan.FromHours(12), IsAuto: false),
        new ChartPeriod("24h", "24h", TimeSpan.FromHours(24), IsAuto: false),
        new ChartPeriod("day", "Day", null, IsAuto: false, HistoryCalendarUnit.Day),
        new ChartPeriod("week", "Week", null, IsAuto: false, HistoryCalendarUnit.Week),
        new ChartPeriod("month", "Month", null, IsAuto: false, HistoryCalendarUnit.Month),
    };

    /// <summary>
    /// A range preset of the history dialog: the time span that ends now.
    /// </summary>
    /// <param name="Label">The text of the range select.</param>
    /// <param name="Range">The time span.</param>
    internal readonly record struct RangePreset(string Label, TimeSpan Range);

    /// <summary>The range presets in display order, from the shortest to the longest.</summary>
    internal static readonly IReadOnlyList<RangePreset> RangePresets = new[]
    {
        new RangePreset("Last hour", TimeSpan.FromHours(1)),
        new RangePreset("Last 6 hours", TimeSpan.FromHours(6)),
        new RangePreset("Last 24 hours", TimeSpan.FromHours(24)),
        new RangePreset("Last 7 days", TimeSpan.FromDays(7)),
        new RangePreset("Last 30 days", TimeSpan.FromDays(30)),
        new RangePreset("Last 90 days", TimeSpan.FromDays(90)),
        new RangePreset("Last year", TimeSpan.FromDays(365)),
    };

    /// <summary>The longest range <see cref="TryGetRange"/> takes.</summary>
    private static readonly TimeSpan MaximumRange = TimeSpan.FromDays(365);

    /// <summary>
    /// Gets the span of a range as a page writes it: a whole number above 0 with the unit m (minutes), h (hours), d (days)
    /// or y (365 days), ignoring case, for example "48h". Fails for anything else and for more than 365 days.
    /// </summary>
    internal static bool TryGetRange(string? text, out TimeSpan range)
    {
        range = default;
        if (string.IsNullOrEmpty(text) ||
            !int.TryParse(text.AsSpan(0, text.Length - 1), NumberStyles.None, CultureInfo.InvariantCulture, out var count))
        {
            return false;
        }

        TimeSpan? unit = char.ToLowerInvariant(text[^1]) switch
        {
            'm' => TimeSpan.FromMinutes(1),
            'h' => TimeSpan.FromHours(1),
            'd' => TimeSpan.FromDays(1),
            'y' => TimeSpan.FromDays(365),
            _ => null
        };

        // Compared before multiplying, which would overflow for a large count.
        if (unit is not { } length || count == 0 || count > MaximumRange / length)
        {
            return false;
        }

        range = count * length;
        return true;
    }

    /// <summary>Finds a period by its short name, ignoring case.</summary>
    internal static bool TryGetPeriod(string? shortName, out ChartPeriod period)
    {
        foreach (var candidate in Periods)
        {
            if (string.Equals(candidate.ShortName, shortName, StringComparison.OrdinalIgnoreCase))
            {
                period = candidate;
                return true;
            }
        }

        period = default;
        return false;
    }

    /// <summary>The name that <see cref="TryGetAggregation"/> takes for <see cref="HistoryAggregations.TimeWeightedAverage"/> as well.</summary>
    internal const string AverageAlias = "Average";

    /// <summary>
    /// Finds an aggregation of <see cref="HistoryAggregations.All"/> by its name, or the time-weighted average by
    /// <see cref="AverageAlias"/>, ignoring case.
    /// </summary>
    internal static bool TryGetAggregation(string? name, out string aggregation)
    {
        if (string.Equals(name, AverageAlias, StringComparison.OrdinalIgnoreCase))
        {
            aggregation = HistoryAggregations.TimeWeightedAverage;
            return true;
        }

        foreach (var candidate in HistoryAggregations.All)
        {
            if (string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase))
            {
                aggregation = candidate;
                return true;
            }
        }

        aggregation = string.Empty;
        return false;
    }

    /// <summary>Gets the name of an aggregation in a select or a note, for example "Average" for the time-weighted average.</summary>
    internal static string GetAggregationLabel(string aggregation) => aggregation switch
    {
        HistoryAggregations.TimeWeightedAverage => "Average",
        HistoryAggregations.SampleAverage => "Sample Average",
        _ => aggregation
    };

    /// <summary>
    /// The selections of the history dialog.
    /// </summary>
    /// <param name="RangeIndex">The index in <see cref="RangePresets"/>.</param>
    /// <param name="PeriodIndex">The index in <see cref="Periods"/>.</param>
    /// <param name="Aggregation">The aggregation.</param>
    internal readonly record struct DialogSelection(int RangeIndex, int PeriodIndex, string Aggregation);

    /// <summary>
    /// Gets the selections the history dialog opens with: those of <paramref name="settings"/> that it can show, otherwise
    /// the last hour, the first offered aggregation, and the Auto period, or raw samples when <paramref name="opensOnRawSamples"/>. A range
    /// that is no preset selects the shortest preset at least as long, or the longest preset for a longer range, and a fixed
    /// period that divides the preset into too many buckets counts as none, see <see cref="FitsMaxPoints"/>.
    /// </summary>
    /// <param name="settings">The selections asked for, or null.</param>
    /// <param name="offeredAggregations">The aggregations the dialog offers for the property, see <see cref="GateAggregations"/>.</param>
    /// <param name="opensOnRawSamples">Whether the dialog opens on raw samples when <paramref name="settings"/> asks for no period.</param>
    internal static DialogSelection GetInitialSelection(
        PropertyHistoryDialogSettings? settings, IReadOnlyList<string> offeredAggregations, bool opensOnRawSamples)
    {
        var rangeIndex = 0;
        if (settings?.Range is { } range && range > TimeSpan.Zero)
        {
            rangeIndex = RangePresets.Count - 1;
            for (var index = 0; index < RangePresets.Count; index++)
            {
                if (RangePresets[index].Range >= range)
                {
                    rangeIndex = index;
                    break;
                }
            }
        }

        // A discrete or JSON property defaults to raw samples: its transitions are the data, and bucketing would only
        // round them to the bucket edge, or carry the held value into every bucket.
        var periodIndex = opensOnRawSamples ? FindRawPeriodIndex() : 0;
        if (settings?.Period is { } period &&
            (period.Bucket is not { } size || FitsMaxPoints(RangePresets[rangeIndex].Range, size)))
        {
            for (var index = 0; index < Periods.Count; index++)
            {
                if (Periods[index] == period)
                {
                    periodIndex = index;
                    break;
                }
            }
        }

        var aggregation = SelectAggregation(offeredAggregations, settings?.Aggregation);
        return new DialogSelection(rangeIndex, periodIndex, aggregation);
    }

    /// <summary>
    /// Selects the <paramref name="requested"/> aggregation when it is offered, otherwise the first offered one, or
    /// <see cref="HistoryAggregations.Last"/> when none is offered.
    /// </summary>
    /// <param name="offered">The offered aggregations, see <see cref="GateAggregations"/>.</param>
    /// <param name="requested">The aggregation asked for as written, see <see cref="TryGetAggregation"/>, or null.</param>
    internal static string SelectAggregation(IReadOnlyList<string> offered, string? requested)
    {
        if (TryGetAggregation(requested, out var aggregation) && offered.Contains(aggregation))
        {
            return aggregation;
        }

        return offered.Count > 0 ? offered[0] : HistoryAggregations.Last;
    }

    private static int FindRawPeriodIndex()
    {
        for (var index = 0; index < Periods.Count; index++)
        {
            if (Periods[index].IsRaw)
            {
                return index;
            }
        }

        return 0;
    }

    /// <summary>
    /// Resolves the effective bucket for a selected period: an auto period uses <see cref="AutoBucket"/> over the
    /// current range (clamped to <paramref name="availableCoverage"/> when supplied), with fewer buckets for bars, which
    /// take the calendar day, week or month in <paramref name="timeZone"/> once a bucket spans a day or more; a calendar
    /// period is aligned to local period starts in <paramref name="timeZone"/>; any other period uses its fixed
    /// <see cref="ChartPeriod.Bucket"/> (null means a raw query).
    /// </summary>
    public static HistoryBucket? ResolveBucket(
        ChartPeriod period, TimeSpan range, TimeZoneInfo timeZone, TimeSpan? availableCoverage = null, bool isBars = false)
    {
        if (period.CalendarUnit is { } unit)
        {
            return HistoryBucket.Calendar(unit, timeZone);
        }

        if (!period.IsAuto)
        {
            return period.Bucket;
        }

        var size = AutoBucket(range, availableCoverage, isBars ? AutoBarBuckets : AutoLineBuckets);

        // A bar of a day or longer is an amount per day, week or month, which the epoch grid would split at UTC midnight.
        return !isBars || size < TimeSpan.FromDays(1) ? size :
            HistoryBucket.Calendar(
                size >= TimeSpan.FromDays(30) ? HistoryCalendarUnit.Month :
                size >= TimeSpan.FromDays(7) ? HistoryCalendarUnit.Week :
                HistoryCalendarUnit.Day,
                timeZone);
    }

    /// <summary>
    /// Gets the start of the window of a range that ends at <paramref name="to"/>: <paramref name="to"/> minus
    /// <paramref name="range"/>, except for a calendar bucket, whose window holds as many whole periods as the range lasts
    /// on average, rounded and at least one, the newest ending at <paramref name="to"/>. A range of seven days in days then shows
    /// today and the six days before it, and a year in months this month and the eleven before it.
    /// </summary>
    /// <param name="to">The end of the window.</param>
    /// <param name="range">The time span that ends at <paramref name="to"/>.</param>
    /// <param name="bucket">The bucket of the query, or null for raw samples.</param>
    internal static DateTimeOffset GetWindowStart(DateTimeOffset to, TimeSpan range, HistoryBucket? bucket)
    {
        if (bucket is not { CalendarUnit: { } unit } calendar)
        {
            return to - range;
        }

        // Counted rather than subtracted, so that a change of the clocks, a weekday or a leap day does not change how many
        // periods the window holds.
        var averageLength = unit switch
        {
            HistoryCalendarUnit.Day => TimeSpan.FromDays(1),
            HistoryCalendarUnit.Week => TimeSpan.FromDays(7),
            HistoryCalendarUnit.Month => TimeSpan.FromDays(365.2425 / 12),
            _ => TimeSpan.FromDays(365.2425)
        };
        var count = Math.Max(1, (int)Math.Round(range / averageLength, MidpointRounding.AwayFromZero));
        var start = BucketAlignment.Start(to.AddTicks(-1), calendar);
        for (var period = 1; period < count; period++)
        {
            start = BucketAlignment.Start(start.AddTicks(-1), calendar);
        }

        return start;
    }

    /// <summary>
    /// Gets the start of every bucket that a query of [<paramref name="from"/>, <paramref name="to"/>) in
    /// <paramref name="bucket"/> returns, ascending: at most <see cref="MaxPoints"/>, the newest ones. The first bucket
    /// can start before <paramref name="from"/>.
    /// </summary>
    internal static IReadOnlyList<DateTimeOffset> GetBucketStarts(DateTimeOffset from, DateTimeOffset to, HistoryBucket bucket)
    {
        if (from >= to)
        {
            return [];
        }

        var starts = new List<DateTimeOffset>();
        for (var start = BucketAlignment.FirstBucketStart(from, to, bucket, MaxPoints);
             start < to;
             start = BucketAlignment.Next(start, bucket))
        {
            starts.Add(start);
        }

        return starts;
    }

    /// <summary>
    /// Gets the typical length of a bucket: its size, or for a calendar period a day, a week, 31 days or 366 days, the
    /// longest the period can be apart from a change of the clocks.
    /// </summary>
    internal static TimeSpan GetNominalLength(HistoryBucket bucket) => bucket.FixedSize ?? bucket.CalendarUnit switch
    {
        HistoryCalendarUnit.Day => TimeSpan.FromDays(1),
        HistoryCalendarUnit.Week => TimeSpan.FromDays(7),
        HistoryCalendarUnit.Month => TimeSpan.FromDays(31),
        _ => TimeSpan.FromDays(366)
    };

    /// <summary>
    /// Resolves the half-open [from, to) UTC window for a custom date range. The picked "To" date is treated as the
    /// end of that day (the start of the following day), so the selected To day is fully included and a single picked
    /// day (From == To) yields a full one-day window instead of an empty one. The picked "From" date stays at the
    /// start of its day. Wall-clock picks are converted with <paramref name="toUtc"/>; an unset side falls back to
    /// <paramref name="now"/> (To) or one hour before To (From). A genuinely inverted pick still yields to &lt;= from,
    /// so the caller's "to must be after from" guard rejects it.
    /// </summary>
    public static (DateTimeOffset From, DateTimeOffset To) ResolveCustomRange(
        DateTime? customFrom, DateTime? customTo, DateTimeOffset now, Func<DateTime, DateTimeOffset> toUtc)
    {
        var to = customTo is { } pickedTo ? toUtc(pickedTo.Date.AddDays(1)) : now;
        var from = customFrom is { } pickedFrom ? toUtc(pickedFrom) : to.AddHours(-1);
        return (from, to);
    }

    /// <summary>
    /// Formats a duration as a short human label in its largest unit up to days: seconds and minutes as whole numbers,
    /// hours and days with up to one decimal, for example "10s", "5m", "1.5h" or "2d".
    /// </summary>
    internal static string FormatDuration(TimeSpan duration)
    {
        if (duration.TotalMinutes < 1) return $"{duration.TotalSeconds:0}s";
        if (duration.TotalHours < 1) return $"{duration.TotalMinutes:0}m";
        if (duration.TotalDays < 1) return $"{duration.TotalHours:0.#}h";
        return $"{duration.TotalDays:0.#}d";
    }

    /// <summary>Returns a short human description of an aggregation identifier, for a helper line under the select.</summary>
    public static string DescribeAggregation(string aggregation) => aggregation switch
    {
        HistoryAggregations.Delta => "increase of the counter",
        HistoryAggregations.Integral => "value times hours, such as energy from power",
        HistoryAggregations.TimeWeightedAverage => "time-weighted average",
        HistoryAggregations.SampleAverage => "count-weighted mean",
        HistoryAggregations.Last => "last value",
        HistoryAggregations.First => "first value",
        HistoryAggregations.Minimum => "minimum",
        HistoryAggregations.Maximum => "maximum",
        HistoryAggregations.Sum => "sum",
        HistoryAggregations.Count => "sample count",
        HistoryAggregations.StandardDeviation => "sample std. deviation",
        _ => aggregation
    };

    /// <summary>
    /// Returns a short human description of a selected period for a helper line: Auto shows its resolved bucket
    /// ("about 15s") or "auto" if not yet resolved; a calendar period, also one that Auto resolved to, names its unit ("calendar days"); a fixed period
    /// shows "{size} buckets"; None shows "raw samples".
    /// </summary>
    public static string DescribePeriod(ChartPeriod period, HistoryBucket? resolvedBucket)
    {
        // An auto period of bars can resolve to a calendar period as well.
        var calendarUnit = period.CalendarUnit ?? resolvedBucket?.CalendarUnit;
        if (period.IsAuto && calendarUnit is null)
        {
            return resolvedBucket is { FixedSize: { } bucket } ? $"about {FormatDuration(bucket)}" : "auto";
        }

        if (calendarUnit is { } unit)
        {
            return unit switch
            {
                HistoryCalendarUnit.Day => "calendar days",
                HistoryCalendarUnit.Week => "weeks from Monday",
                HistoryCalendarUnit.Month => "calendar months",
                _ => "calendar years"
            };
        }

        return period.Bucket is { } fixedBucket ? $"{FormatDuration(fixedBucket)} buckets" : "raw samples";
    }

    /// <summary>The number of buckets <see cref="AutoBucket"/> aims at for lines.</summary>
    internal const int AutoLineBuckets = 200;

    /// <summary>
    /// The number of buckets <see cref="AutoBucket"/> aims at for bars, fewer than for lines, because every bar takes some
    /// pixels of its own.
    /// </summary>
    internal const int AutoBarBuckets = 50;

    /// <summary>
    /// Returns a "nice" bucket size approximately <c>target / <paramref name="bucketCount"/></c> (about that many buckets
    /// across the target span).
    /// When <paramref name="availableCoverage"/> is greater than zero and narrower than <paramref name="range"/>,
    /// the bucket is computed from the coverage instead, so a range far wider than the recorded data still picks a
    /// bucket small enough to fit the data (otherwise the buckets would be larger than any store's coverage and
    /// nothing would render).
    /// </summary>
    /// <remarks>
    /// The result is never small enough to divide <paramref name="range"/> into more than <see cref="MaxPoints"/>
    /// intervals, which holds as long as the range fits within the coarsest rung times that cap. Sizing from the
    /// coverage alone satisfies the clamp above but ignores that the query still spans the whole range, so a system
    /// recording for five minutes asked for an hour picked a one-second bucket, and every such chart reported
    /// truncation for having too little data rather than too much.
    /// </remarks>
    public static TimeSpan AutoBucket(TimeSpan range, TimeSpan? availableCoverage = null, int bucketCount = AutoLineBuckets)
    {
        var target = availableCoverage is { } coverage && coverage > TimeSpan.Zero && coverage < range
            ? coverage
            : range;

        var capTicks = GetSmallestBucketTicks(range);
        var targetTicks = TimeSpan.FromTicks(
            Math.Max(Math.Max(target.Ticks / Math.Max(1, bucketCount), capTicks), TimeSpan.TicksPerSecond));
        foreach (var candidate in Ladder)
        {
            if (candidate >= targetTicks)
            {
                return candidate;
            }
        }

        return Ladder[^1];
    }

    /// <summary>Gets whether a query of <paramref name="range"/> in buckets of <paramref name="bucket"/> returns every bucket, see <see cref="MaxPoints"/>.</summary>
    internal static bool FitsMaxPoints(TimeSpan range, TimeSpan bucket) => bucket.Ticks >= GetSmallestBucketTicks(range);

    // Rounded up, and against one fewer than the cap: the first bucket starts at or before the query's start, so a
    // range can span one interval more than dividing it by the bucket suggests. Guarded against overflow, which would
    // turn the floor negative and silently stop capping anything at all.
    private static long GetSmallestBucketTicks(TimeSpan range) =>
        range.Ticks > long.MaxValue - MaxPoints ? long.MaxValue : (range.Ticks + MaxPoints - 2) / (MaxPoints - 1);

    /// <summary>
    /// Returns true when a property holds a discrete state rather than a measurement, so its history
    /// reads as a sequence of steps between named values instead of a curve. Booleans, enums, and
    /// strings qualify by type; anything else opts in with <c>[State(IsDiscrete = true)]</c>. A type history records
    /// as JSON (<see cref="HistoryEligibility.IsRecordedAsJson"/>) is never discrete.
    /// </summary>
    public static bool IsDiscrete(Type propertyType, bool isDiscreteState)
    {
        var type = Nullable.GetUnderlyingType(propertyType) ?? propertyType;
        return type == typeof(bool) || type == typeof(string) || type.IsEnum ||
            (isDiscreteState && !HistoryEligibility.IsRecordedAsJson(propertyType));
    }

    /// <summary>
    /// Builds the rows of the dialog's table, newest first. With <paramref name="keepsRecordedNulls"/>, a null is a
    /// recorded null and shows as "no value"; otherwise a null is left out. For raw samples, the value held at
    /// <paramref name="from"/> is the oldest row unless a sample sits exactly at <paramref name="from"/>.
    /// </summary>
    /// <param name="heldAtStart">The value held entering the window, or null when it is unknown or not shown.</param>
    /// <param name="from">The start of the window.</param>
    /// <param name="points">The points of the series, ascending by time.</param>
    /// <param name="isRaw">Whether the points are raw samples rather than buckets.</param>
    /// <param name="keepsRecordedNulls">Whether a null point is a recorded null to show, as for raw samples of a
    /// JSON value.</param>
    internal static List<(DateTimeOffset Time, string Value)> BuildTableRows(
        HistoryPoint? heldAtStart, DateTimeOffset from, IReadOnlyList<HistoryPoint> points, bool isRaw,
        bool keepsRecordedNulls)
    {
        var rows = new List<(DateTimeOffset Time, string Value)>(points.Count + 1);
        for (var index = points.Count - 1; index >= 0; index--)
        {
            var point = points[index];
            if (keepsRecordedNulls || point.Json is not null)
            {
                rows.Add((point.Timestamp, FormatTableValue(point)));
            }
        }

        if (isRaw && heldAtStart is { } held && (points.Count == 0 || points[0].Timestamp > from))
        {
            rows.Add((from, FormatTableValue(held)));
        }

        return rows;
    }

    /// <summary>
    /// Formats a point of the dialog's table: an object as its top-level members as name value pairs, a string as its
    /// text, any other value as its JSON text.
    /// </summary>
    internal static string FormatTableValue(HistoryPoint point)
    {
        if (point.Json is not { } json)
        {
            return "no value";
        }

        if (json.ValueKind != JsonValueKind.Object)
        {
            return FormatTableMember(json);
        }

        if (IsOversizePlaceholder(json))
        {
            return OversizeText;
        }

        var members = string.Join(", ", json.EnumerateObject().Select(member => $"{member.Name} {FormatTableMember(member.Value)}"));
        return members.Length > 0 ? members : "(empty)";
    }

    private const string OversizeText = "(value too large)";

    private static bool IsOversizePlaceholder(JsonElement json) => json.TryGetProperty("$oversize", out _);

    private static string FormatTableMember(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();

    /// <summary>
    /// The aggregations to offer, in display order (time-weighted average first for numeric), gated by:
    /// cumulative counters offer only Last/First/Minimum/Maximum/Count/Delta; discrete values and JSON columns
    /// offer only Last/First/Count; other numeric columns offer the full set except Delta, and Integral only for a
    /// <paramref name="unit"/> that has an hour-based counterpart (see <see cref="HistoryIntegralUnits"/>); then intersected
    /// with the union of stores' SupportedAggregations (plus the AlwaysAvailable set, which is never filtered out).
    ///
    /// A mean of a discrete value is not wrong so much as unanswerable: averaging "On" and "Off" yields a
    /// duty cycle, which is a different question from the one the history dialog asks.
    /// </summary>
    public static IReadOnlyList<string> GateAggregations(
        ValueColumn column, bool isCumulative, StateUnit unit, IReadOnlySet<string> storeUnion, bool isDiscrete = false)
    {
        IReadOnlyList<string> ordered = isCumulative
            ? CounterAggregations
            : isDiscrete || column == ValueColumn.Json
                ? DiscreteAggregations
                : NumberAggregations;

        var allowed = new HashSet<string>(storeUnion, StringComparer.Ordinal);
        allowed.UnionWith(HistoryAggregations.AlwaysAvailable);
        if (!IsIntegralOffered(isCumulative, unit))
        {
            allowed.Remove(HistoryAggregations.Integral);
        }

        return ordered.Where(allowed.Contains).ToArray();
    }

    /// <summary>
    /// Gets whether a chart offers <see cref="HistoryAggregations.Integral"/> for a property: a number that is no counter, in
    /// a unit with an hour-based counterpart (see <see cref="HistoryIntegralUnits"/>).
    /// </summary>
    internal static bool IsIntegralOffered(bool isCumulative, StateUnit unit) =>
        !isCumulative && HistoryIntegralUnits.TryGetIntegralUnit(unit, out _);

    /// <summary>
    /// Gets whether an aggregation of a property is a total that bars can show: <see cref="HistoryAggregations.Delta"/> of a
    /// counter, or <see cref="HistoryAggregations.Integral"/> of a property that offers it, see <see cref="IsIntegralOffered"/>.
    /// </summary>
    internal static bool IsTotalOffered(string aggregation, bool isCumulative, StateUnit unit) =>
        aggregation == HistoryAggregations.Delta && isCumulative ||
        aggregation == HistoryAggregations.Integral && IsIntegralOffered(isCumulative, unit);

    /// <summary>
    /// Gets the unit of the points an aggregation returns for a property in <paramref name="unit"/>: none for a count of
    /// samples, the hour-based unit for <see cref="HistoryAggregations.Integral"/>, such as Wh for W, and else the unit itself.
    /// </summary>
    internal static StateUnit GetPointUnit(StateUnit unit, string aggregation) => aggregation switch
    {
        HistoryAggregations.Count => StateUnit.Default,
        HistoryAggregations.Integral when HistoryIntegralUnits.TryGetIntegralUnit(unit, out var integralUnit) => integralUnit,
        _ => unit
    };

    /// <summary>
    /// Gets whether bucketed points of an aggregation are totals per bucket that a chart draws as bars:
    /// <see cref="HistoryAggregations.Delta"/> and <see cref="HistoryAggregations.Integral"/>.
    /// </summary>
    internal static bool IsBarAggregation(string aggregation) =>
        aggregation is HistoryAggregations.Delta or HistoryAggregations.Integral;

    /// <summary>
    /// One constant-value run of a discrete property's history. <see cref="IsUnknown"/> means the value
    /// of the span is not known: no store vouches for it, or no sample of its coverage session precedes
    /// it. A null <see cref="Label"/> on a known span means the value was recorded as absent.
    /// </summary>
    public readonly record struct StateSegment(
        DateTimeOffset Start, DateTimeOffset End, string? Label, bool IsUnknown)
    {
        public TimeSpan Duration => End - Start;
    }

    /// <summary>
    /// Builds the state timeline for a discrete property: the [from, to) window split into constant-value
    /// runs. A value holds until the next sample (the same last-observation-carried-forward rule the
    /// stores use), so <paramref name="valueAtStart"/> supplies what was held entering the window, which a
    /// raw query cannot return.
    ///
    /// Spans outside <paramref name="coverage"/> become unknown segments rather than extending the
    /// neighbouring value across them: a gap means no store can say whether the value changed, which is
    /// precisely the distinction a line chart cannot draw. A held value is cleared at every coverage gap,
    /// so a covered span is unknown as well until the first sample of its coverage range, unless
    /// <paramref name="valueAtStart"/> holds it from the window start.
    ///
    /// <paramref name="points"/> and <paramref name="coverage"/> must be ascending by time, which is what
    /// every store and the merger return.
    /// </summary>
    public static IReadOnlyList<StateSegment> BuildStateSegments(
        IReadOnlyList<HistoryPoint> points,
        HistoryPoint? valueAtStart,
        DateTimeOffset from,
        DateTimeOffset to,
        IReadOnlyList<HistoryCoverage> coverage,
        Func<HistoryPoint, string?> format)
    {
        if (to <= from)
        {
            return [];
        }

        // Every instant where the rendered run can change: a new sample, or a coverage edge.
        var boundaries = new SortedSet<DateTimeOffset> { from, to };
        foreach (var point in points)
        {
            if (point.Timestamp > from && point.Timestamp < to)
            {
                boundaries.Add(point.Timestamp);
            }
        }

        foreach (var range in coverage)
        {
            if (range.From > from && range.From < to) boundaries.Add(range.From);
            if (range.To > from && range.To < to) boundaries.Add(range.To);
        }

        var segments = new List<StateSegment>();
        var ordered = boundaries.ToArray();

        // Cursors over the ascending points and ranges, so the walk stays linear rather than
        // rescanning both lists at every boundary.
        var pointIndex = 0;
        var coverageIndex = 0;
        var held = valueAtStart is { } seed && seed.Timestamp <= from ? seed : null;

        for (var index = 0; index < ordered.Length - 1; index++)
        {
            var start = ordered[index];
            var end = ordered[index + 1];

            while (pointIndex < points.Count && points[pointIndex].Timestamp <= start)
            {
                held = points[pointIndex];
                pointIndex++;
            }

            while (coverageIndex < coverage.Count && coverage[coverageIndex].To <= start)
            {
                coverageIndex++;
            }

            var isCovered = coverageIndex < coverage.Count &&
                coverage[coverageIndex].Contains(new HistoryCoverage(start, end));
            if (!isCovered)
            {
                held = null;
            }

            // A held point whose value is null was recorded as absent, which is known and not a gap.
            var label = held is not null ? format(held) : null;
            segments.Add(new StateSegment(start, end, label, IsUnknown: held is null));
        }

        return Coalesce(segments);
    }

    /// <summary>
    /// Merges neighbouring runs that render identically, so a boundary that changed nothing observable
    /// (a coverage edge mid-run, or a sample that repeated the current value) does not split the band.
    /// </summary>
    private static List<StateSegment> Coalesce(List<StateSegment> segments)
    {
        var merged = new List<StateSegment>(segments.Count);
        foreach (var segment in segments)
        {
            if (merged.Count > 0 &&
                merged[^1].IsUnknown == segment.IsUnknown &&
                merged[^1].Label == segment.Label)
            {
                merged[^1] = merged[^1] with { End = segment.End };
            }
            else
            {
                merged.Add(segment);
            }
        }

        return merged;
    }

    /// <summary>
    /// Formats a point as the display value of a discrete property: booleans read as Yes/No (matching the
    /// subject browser), everything else as its recorded JSON or numeric value. Returns null for a point
    /// carrying no value at all, which the timeline renders as an absent value.
    /// </summary>
    public static string? FormatDiscreteValue(HistoryPoint point, Type propertyType)
    {
        var type = Nullable.GetUnderlyingType(propertyType) ?? propertyType;
        if (point.Json is { } json)
        {
            // An oversize string is recorded as a placeholder object rather than the value itself;
            // showing its raw JSON as a state label is worse than saying what happened.
            if (json.ValueKind == JsonValueKind.Object)
            {
                return IsOversizePlaceholder(json) ? OversizeText : json.ToString();
            }

            if (json.ValueKind != JsonValueKind.String)
            {
                return json.ToString();
            }

            // An empty string is a real value, but an empty label renders as a coloured run with a
            // blank legend entry, which reads as a bug.
            var text = json.GetString();
            return string.IsNullOrEmpty(text) ? "(empty)" : text;
        }

        if (point.Number is not { } number)
        {
            return null;
        }

        return type == typeof(bool) ? (number != 0 ? "Yes" : "No") : number.ToString(CultureInfo.CurrentCulture);
    }

    /// <summary>
    /// Replaces each <c>Count</c>, <c>Sum</c> or <c>Integral</c> recorded for less than <see cref="MinimumRecordedShare"/> of
    /// its bucket with a gap, and returns the recorded share of each partly recorded <c>Integral</c> bucket that stays, or
    /// null when there is none. The recorded time is <see cref="HistoryIntegralPoint.KnownDuration"/> for <c>Integral</c>, else what
    /// <paramref name="coverage"/> covers. Returns <paramref name="points"/> itself for any other aggregation or a raw query.
    /// </summary>
    /// <param name="points">The bucket points, ascending.</param>
    /// <param name="aggregation">The aggregation of the points.</param>
    /// <param name="bucket">The bucket, or null for raw samples.</param>
    /// <param name="to">The end of the window, where the newest bucket is cut.</param>
    /// <param name="coverage">The normalized coverage of the series.</param>
    internal static (IReadOnlyList<HistoryPoint> Points, IReadOnlyDictionary<DateTimeOffset, double>? PartialShares) HidePartialTotals(
        IReadOnlyList<HistoryPoint> points,
        string aggregation,
        HistoryBucket? bucket,
        DateTimeOffset to,
        ImmutableArray<HistoryCoverage> coverage)
    {
        if (bucket is not { } size ||
            aggregation is not (HistoryAggregations.Count or HistoryAggregations.Sum or HistoryAggregations.Integral))
        {
            return (points, null);
        }

        HistoryPoint[]? shown = null;
        Dictionary<DateTimeOffset, double>? partialShares = null;
        for (var index = 0; index < points.Count; index++)
        {
            var point = points[index];
            if (point.Number is null)
            {
                continue;
            }

            var window = BucketAlignment.MeasuredWindow(point.Timestamp, size, to);
            var length = window.To - window.From;
            var recorded = point is HistoryIntegralPoint integral
                ? integral.KnownDuration
                : HistoryCoverage.CoveredDuration(coverage, window);
            // Nothing recorded means no owner covered the bucket, which a consistent merger answers with no value.
            if (recorded >= length || recorded == TimeSpan.Zero)
            {
                continue;
            }

            var share = recorded / length;
            if (share >= MinimumRecordedShare)
            {
                // Only Integral is drawn as bars, whose tooltip names the share.
                if (aggregation == HistoryAggregations.Integral)
                {
                    (partialShares ??= [])[point.Timestamp] = share;
                }

                continue;
            }

            shown ??= points.ToArray();
            shown[index] = point with { Number = null };
        }

        return (shown ?? points, partialShares);
    }

    /// <summary>
    /// Splits a point sequence into contiguous runs of numeric points, breaking at every null
    /// (empty-bucket) entry. Each run renders as one chart line so gaps appear as visual breaks.
    /// A single-point run is widened into a flat two-point run so a line chart draws it, ending at the
    /// earliest of the end of its <paramref name="bucket"/>, the next point in
    /// <paramref name="points"/>, and <paramref name="windowEnd"/>. A null bucket (raw samples) holds the
    /// point until the next point or the window end.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<HistoryPoint>> SplitIntoGapRuns(
        IReadOnlyList<HistoryPoint> points, HistoryBucket? bucket, DateTimeOffset windowEnd)
    {
        var runs = new List<IReadOnlyList<HistoryPoint>>();
        List<HistoryPoint>? current = null;
        foreach (var point in points)
        {
            if (point.Number is null)
            {
                AddRun(runs, current, bucket, point.Timestamp < windowEnd ? point.Timestamp : windowEnd);
                current = null;
                continue;
            }

            current ??= new List<HistoryPoint>();
            current.Add(point);
        }

        AddRun(runs, current, bucket, windowEnd);
        return runs;
    }

    private static void AddRun(
        List<IReadOnlyList<HistoryPoint>> runs, List<HistoryPoint>? run, HistoryBucket? bucket, DateTimeOffset limit)
    {
        if (run is not { Count: > 0 })
        {
            return;
        }

        if (run.Count == 1)
        {
            var point = run[0];
            var end = limit;
            if (bucket is { } size)
            {
                var widthEnd = BucketAlignment.Next(point.Timestamp, size);
                if (widthEnd < end)
                {
                    end = widthEnd;
                }
            }

            run.Add(point with { Timestamp = end });
        }

        runs.Add(run);
    }
}
