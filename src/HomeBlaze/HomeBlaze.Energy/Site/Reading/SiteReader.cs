using System.Collections.Immutable;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Energy.Site.Reading.Meters;
using HomeBlaze.Energy.Site.Reading.Values;
using HomeBlaze.Energy.Surplus;

namespace HomeBlaze.Energy.Site.Reading;

/// <summary>
/// Reads what flows through a site now. It is the live counterpart of what a simulation reads from the history, with the same signs and the same rule for a
/// battery that reports no power.
/// </summary>
/// <remarks>The production is not read, because the surplus follows from the grid and the batteries. One read at a time, it is not thread-safe.</remarks>
/// <param name="values">Reads the values of the devices.</param>
/// <param name="timeProvider">The clock.</param>
internal sealed class SiteReader(LiveValueReader values, TimeProvider timeProvider)
{
    private readonly FrozenMeterRule _frozenMeterRule = new();
    private readonly Dictionary<string, IdleBatteryRule> _idleRules = new(StringComparer.Ordinal);

    /// <summary>
    /// Reads the grid meters and the batteries.
    /// </summary>
    /// <param name="site">The meters and batteries. The configuration must be valid for a simulation.</param>
    /// <param name="loads">What was read from all loads in this cycle, by name.</param>
    public SiteReadingResult Read(EnergySite site, IReadOnlyDictionary<string, LoadPowerReading> loads)
    {
        var grid = Array.ConvertAll(site.GridMeters, meter => values.Read(meter.Path!, StateUnit.Watt));
        var batteries = Array.ConvertAll(site.Batteries, ReadBattery);
        decimal? gridPower = Array.TrueForAll(grid, meter => meter.Value is not null)
            ? site.GridMeters.Zip(grid, (meter, power) => GetPower(power, meter.IsInverted)).Sum()
            : null;
        var frozen = _frozenMeterRule.FindProblem(
            timeProvider.GetUtcNow(), loads, grid, gridPower, Array.ConvertAll(batteries, battery => battery.Power));

        var missing = ImmutableArray.CreateBuilder<MissingInput>();
        for (var index = 0; index < grid.Length; index++)
        {
            AddIfMissing(missing, $"Grid meter {index + 1}", site.GridMeters[index].Path!, grid[index], frozen);
        }

        for (var index = 0; index < batteries.Length; index++)
        {
            AddIfMissing(missing, $"Battery {index + 1}", site.Batteries[index].LevelPath!, batteries[index].Level);
            AddIfMissing(missing, $"Battery {index + 1}", site.Batteries[index].PowerPath!, batteries[index].Power);
        }

        return new SiteReadingResult(missing.Count == 0 ? CreateReading(site, gridPower!.Value, batteries) : null, missing.ToImmutable());
    }

    private static SiteReading CreateReading(EnergySite site, decimal gridPower, (LiveValue Power, LiveValue Level)[] batteries)
    {
        if (batteries.Length == 0)
        {
            return new SiteReading(gridPower, null, null);
        }

        var capacity = site.Batteries.Sum(battery => battery.Capacity!.Value);
        return new SiteReading(
            gridPower,
            site.Batteries.Zip(batteries, (battery, values) => GetPower(values.Power, battery.IsInverted)).Sum(),
            site.Batteries.Zip(batteries, (battery, values) => battery.Capacity!.Value / capacity * values.Level.Value!.Value).Sum());
    }

    private (LiveValue Power, LiveValue Level) ReadBattery(BatteryReference battery)
    {
        var power = values.Read(battery.PowerPath!, StateUnit.Watt);
        var level = values.Read(battery.LevelPath!, StateUnit.Percent);
        if (level.Value is { } reported && !IdleBatteryRule.IsLevel((double)reported))
        {
            level = LiveValue.Missing(MissingReason.Empty, "reports a level that is not from 0 to 1");
        }

        // A power that is missing for another reason than that the battery reports none says nothing about the battery.
        return power.MissingReason is null or MissingReason.Empty && GetIdleRule(battery, level) is { } idleRule
            ? (FollowIdleBattery(idleRule, power, level), level)
            : (power, level);
    }

    // Null as long as the level has never been known.
    private IdleBatteryRule? GetIdleRule(BatteryReference battery, LiveValue level)
    {
        if (!_idleRules.TryGetValue(battery.PowerPath!, out var idleRule) && level.Value is { } firstLevel)
        {
            // The last power before the start is not known here. Without this, a battery that is idle all day would be missing all day, and if it is not
            // idle, its level soon changes.
            _idleRules[battery.PowerPath!] = idleRule = new IdleBatteryRule();
            idleRule.Follow(isPowerKnown: true, (double)firstLevel);
        }

        return idleRule;
    }

    private static LiveValue FollowIdleBattery(IdleBatteryRule idleRule, LiveValue power, LiveValue level)
    {
        if (idleRule.Follow(isPowerKnown: power.Value is not null, (double?)level.Value ?? double.NaN))
        {
            return power with { Value = 0m, MissingReason = null, Problem = null };
        }

        return power.Value is null && level.Value is not null ? power with { Problem = "reports no power although its level has changed" } : power;
    }

    private static decimal GetPower(LiveValue power, bool isInverted) => (isInverted ? -1m : 1m) * power.Value!.Value;

    private static void AddIfMissing(ImmutableArray<MissingInput>.Builder missing, string entry, string path, LiveValue value, string? frozen = null)
    {
        if ((value.Problem ?? frozen) is { } problem)
        {
            missing.Add(new MissingInput(entry, path, problem) { IsTimedOut = value.MissingReason is null or MissingReason.Outdated });
        }
    }
}
