using System.Collections.Immutable;
using HomeBlaze.Energy.Blazor.Texts;
using HomeBlaze.Energy.Results.Profiles;

namespace HomeBlaze.Energy.Blazor.Days;

/// <summary>Says what the charts of a day show, for those who cannot see them.</summary>
/// <param name="start">The start of the first interval of the day.</param>
/// <param name="formatTime">Formats a time.</param>
internal sealed class DayChartSummary(DateTimeOffset start, Func<DateTimeOffset, string> formatTime)
{
    /// <summary>Describes the sun and the house.</summary>
    public string DescribeHouse(DayProfile profile)
    {
        var sunTime = DescribeTime(profile.PvPower) is { } time ? $", {time}" : null;
        return $"Sun: {DescribeMaximum(profile.PvPower)}{sunTime}. House without the cars: {DescribeMaximum(profile.BaseLoad)}.";
    }

    /// <summary>Describes when a car charges.</summary>
    /// <param name="name">The name of the charger.</param>
    /// <param name="isReal">Whether the power without the energy manager is the real one all day.</param>
    /// <param name="withoutManager">The power in W without the energy manager.</param>
    /// <param name="withManager">The power in W with the energy manager.</param>
    public string DescribeCar(string name, bool isReal, ImmutableArray<float> withoutManager, ImmutableArray<float> withManager) =>
        $"{name}: {DescribeWithoutManager(isReal)} {DescribeTime(withoutManager) ?? "not at all"}, with the energy manager {DescribeTime(withManager) ?? "not at all"}.";

    /// <summary>Describes the levels of the house battery.</summary>
    public static string DescribeBattery(DayChartSides sides) =>
        $"House battery: {DescribeWithoutManager(sides.IsRealWithoutManager)} {DescribeLevels(sides.BatteryWithoutManager)}, "
            + $"with the energy manager {DescribeLevels(sides.BatteryWithManager)}.";

    private static string DescribeWithoutManager(bool isReal) => isReal ? "really" : "without the energy manager";

    // An interval can be used in a part only, and there can be pauses.
    private string? DescribeTime(ImmutableArray<float> powers)
    {
        var first = -1;
        var last = -1;
        for (var index = 0; index < powers.Length; index++)
        {
            if (powers[index] >= (float)EnergyFormat.SmallestPower)
            {
                first = first < 0 ? index : first;
                last = index;
            }
        }

        return first < 0 ? null : $"between about {Format(first)} and {Format(last + 1)}";
    }

    private string Format(int index) => formatTime(start + index * DayProfile.Interval);

    private static string DescribeMaximum(ImmutableArray<float> powers)
    {
        var recorded = powers.Where(power => !float.IsNaN(power)).ToArray();
        return recorded.Length == 0 ? "nothing recorded" : $"up to about {EnergyFormat.Power((decimal)recorded.Max())}";
    }

    private static string DescribeLevels(ImmutableArray<float> levels)
    {
        var recorded = levels.Where(level => !float.IsNaN(level)).ToArray();
        return recorded.Length == 0
            ? "nothing recorded"
            : $"between {EnergyFormat.Percent((decimal)recorded.Min())} and {EnergyFormat.Percent((decimal)recorded.Max())}";
    }
}
