using System.Collections.Immutable;
using HomeBlaze.Energy.Blazor.Texts;
using HomeBlaze.Energy.Blazor.Timelines;
using HomeBlaze.Energy.Results.Profiles;
using HomeBlaze.History.Abstractions;
using HomeBlaze.History.Blazor;

namespace HomeBlaze.Energy.Blazor.Days;

/// <summary>
/// Builds the charts of a day: the sun and the house, then every car and the battery, each in reality and with the energy manager. Every chart has
/// few lines and the same time axis, so one sees whether a car charges while the sun shines.
/// </summary>
internal static class DayChartBuilder
{
    // Defined by the page, for light and dark.
    private const string SunColor = "var(--energy-sun)";
    private const string HouseColor = "var(--energy-house)";
    private const string RealColor = "var(--energy-real)";
    private const string ManagedColor = "var(--energy-managed)";

    /// <param name="profile">The course of the day.</param>
    /// <param name="activeTime">When the energy manager really controlled the cars. The real values are then those with it.</param>
    /// <param name="timeZone">The zone of the installation, in which the day begins and ends.</param>
    /// <param name="names">The names of the loads.</param>
    /// <param name="hasBattery">Whether the house has a battery. Without one its values are 0, which would look like an empty battery.</param>
    /// <param name="formatTime">Formats a time in the summaries.</param>
    public static ImmutableArray<DayChartData> Create(
        DayProfile profile,
        ActiveTime activeTime,
        TimeZoneInfo timeZone,
        IReadOnlyDictionary<string, string> names,
        bool hasBattery,
        Func<DateTimeOffset, string> formatTime)
    {
        var sides = new DayChartSides(profile, activeTime);
        var maximum = Math.Ceiling(profile.PvPower
            .Concat(profile.BaseLoad)
            .Concat(sides.Loads.SelectMany(load => load.WithoutManager.Concat(load.WithManager)))
            .Where(power => !float.IsNaN(power))
            .DefaultIfEmpty()
            .Max() / 1000d);

        // Not the whole day, because the chart would then write the weekday at every time.
        var (from, to) = (LocalDay.GetStart(profile.Date, timeZone), LocalDay.GetStart(profile.Date.AddDays(1), timeZone).AddSeconds(-1));

        var summary = new DayChartSummary(profile.Start, formatTime);
        var charts = ImmutableArray.CreateBuilder<DayChartData>();
        Add("Sun and house without the cars, in kW", summary.DescribeHouse(profile), maximum, isPercent: false, ("Sun", SunColor, profile.PvPower), ("House", HouseColor, profile.BaseLoad));
        foreach (var (loadId, withoutManager, withManager) in sides.Loads)
        {
            var name = names.GetValueOrDefault(loadId, loadId);
            Add(
                $"{name}, in kW",
                summary.DescribeCar(name, sides.IsRealWithoutManager, withoutManager, withManager),
                maximum,
                isPercent: false,
                ("Sun", SunColor, profile.PvPower),
                (sides.Title, RealColor, withoutManager),
                (VariantText.WithManager, ManagedColor, withManager));
        }

        if (hasBattery)
        {
            Add(
                "Charge of the house battery, in %",
                DayChartSummary.DescribeBattery(sides),
                100d,
                isPercent: true,
                (sides.Title, RealColor, sides.BatteryWithoutManager),
                (VariantText.WithManager, ManagedColor, sides.BatteryWithManager));
        }

        return charts.ToImmutable();

        void Add(string title, string text, double axisMaximum, bool isPercent, params (string Label, string Color, ImmutableArray<float> Values)[] lines) =>
            charts.Add(new DayChartData(
                title,
                text,
                new HistoryChartData(
                    from,
                    to,
                    HistoryBucket.Fixed(DayProfile.Interval),
                    [.. lines.Select(line => new HistoryChartLine(
                        line.Label, line.Color, GetRuns(line.Values, profile.Start, isPercent ? 1d : 1000d), isPercent))],
                    []),
                axisMaximum));
    }

    // A line ends where nothing was recorded.
    private static List<IReadOnlyList<HistoryPoint>> GetRuns(ImmutableArray<float> values, DateTimeOffset start, double divisor)
    {
        var runs = new List<IReadOnlyList<HistoryPoint>>();
        List<HistoryPoint>? run = null;
        for (var index = 0; index < values.Length; index++)
        {
            if (float.IsNaN(values[index]))
            {
                run = null;
                continue;
            }

            if (run is null)
            {
                run = [];
                runs.Add(run);
            }

            run.Add(new HistoryPoint(start + index * DayProfile.Interval, Math.Round(values[index] / divisor, 3), null));
        }

        return runs;
    }
}
