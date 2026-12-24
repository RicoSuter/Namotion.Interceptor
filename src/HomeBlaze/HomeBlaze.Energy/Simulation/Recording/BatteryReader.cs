using System.Globalization;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Simulation.Recording.Sources;
using HomeBlaze.Energy.Site.Reading;
using HomeBlaze.History.Abstractions;

namespace HomeBlaze.Energy.Simulation.Recording;

/// <summary>
/// Reads the power and the level of one battery, with the power of an idle one according to the <see cref="IdleBatteryRule"/>.
/// </summary>
internal sealed class BatteryReader(RecordedSeries series, RecordedBattery battery)
{
    // With less, a wrong level that a device reports for a while could be most of what is known.
    private static readonly TimeSpan MinimumJudgedTime = TimeSpan.FromHours(1);

    private readonly IdleBatteryRule _idleRule = new();

    /// <summary>
    /// Reads the averages per step, NaN where they are missing. A level that is clearly not from 0 to 1 counts as missing.
    /// </summary>
    /// <returns>The power in W, positive when discharging, and the level from 0 to 1.</returns>
    /// <exception cref="EnergyConfigurationException">
    /// Levels are known for at least an hour, and more than half of them are clearly not from 0 to 1, such as levels in percent.
    /// </exception>
    public async Task<(double[] Power, double[] Level)> ReadAsync(CancellationToken cancellationToken)
    {
        var power = await series.ReadAverageAsync(battery.PowerPath, cancellationToken).ConfigureAwait(false);
        var level = await series.ReadAverageAsync(battery.LevelPath, cancellationToken).ConfigureAwait(false);
        ThrowIfMostlyNoShare(level);
        RemoveNoShares(level);
        if (double.IsNaN(power[0]))
        {
            await FollowStepsBeforeAsync(cancellationToken).ConfigureAwait(false);
        }

        for (var index = 0; index < power.Length; index++)
        {
            power[index] = FollowStep(power[index], level[index]) * (battery.IsInverted ? -1d : 1d);
        }

        return (power, level);
    }

    private void ThrowIfMostlyNoShare(double[] levels)
    {
        var wrong = levels.Where(IsNoShare).ToArray();
        var knownCount = levels.Count(level => !double.IsNaN(level));
        if (knownCount * series.Step >= MinimumJudgedTime && 2 * wrong.Length > knownCount)
        {
            throw new EnergyConfigurationException(string.Create(
                CultureInfo.InvariantCulture,
                $"{battery.Name}: the recorded level of '{battery.LevelPath}' is {wrong[0]:0.##}. It must be from 0 to 1, such as 0.55 for 55 %."));
        }
    }

    // Devices report a wrong level now and then.
    private static void RemoveNoShares(double[] levels)
    {
        for (var index = 0; index < levels.Length; index++)
        {
            levels[index] = IsNoShare(levels[index]) ? double.NaN : levels[index];
        }
    }

    private static bool IsNoShare(double level) => !double.IsNaN(level) && !IdleBatteryRule.IsLevel(level);

    // Starts at the last known power, so that the result does not depend on where the range starts.
    private async Task FollowStepsBeforeAsync(CancellationToken cancellationToken)
    {
        var lastKnown = await series
            .FindLastKnownBeforeAsync(battery.PowerPath, HistoryAggregations.TimeWeightedAverage, cancellationToken)
            .ConfigureAwait(false);

        var isSettled = false;
        for (var from = lastKnown?.Step ?? series.Start; from < series.Start && !isSettled;)
        {
            var count = (int)Math.Min(series.MaximumChunkLength, (series.Start - from) / series.Step);
            var power = await series.ReadAverageAsync(battery.PowerPath, from, count, cancellationToken).ConfigureAwait(false);
            var level = await series.ReadAverageAsync(battery.LevelPath, from, count, cancellationToken).ConfigureAwait(false);
            RemoveNoShares(level);
            for (var index = 0; index < count; index++)
            {
                FollowStep(power[index], level[index]);
            }

            // Without a known power or an idle level, the steps until the start cannot change anything.
            isSettled = double.IsNaN(power[^1]) && !_idleRule.CanBeIdle;

            from += count * series.Step;
        }
    }

    // Returns the power of the next step.
    private double FollowStep(double power, double level) => _idleRule.Follow(isPowerKnown: !double.IsNaN(power), level) ? 0d : power;
}
