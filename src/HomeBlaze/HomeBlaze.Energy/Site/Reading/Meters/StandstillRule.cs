using HomeBlaze.Energy.Site.Reading.Values;

namespace HomeBlaze.Energy.Site.Reading.Meters;

/// <summary>
/// Decides whether the grid power has been the same for longer than in any house while loads run on surplus.
/// </summary>
/// <remarks>It remembers what it has seen, so it must see every cycle.</remarks>
internal sealed class StandstillRule
{
    // Twice as long as a healthy meter in a real house has ever shown the same power.
    private static readonly TimeSpan MaximumDuration = TimeSpan.FromMinutes(10);

    // Less moves while the house battery rests.
    private static readonly TimeSpan MaximumDurationWithIdleBattery = TimeSpan.FromMinutes(15);

    // A battery that works keeps the grid power near 0, for more than an hour also at exactly the same value.
    private const decimal BalancedGridPower = 300m;

    // Since when the grid power has been the same although it should not.
    private DateTimeOffset _since;

    /// <summary>
    /// Takes the next readings.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <param name="hasGridChanged">Whether a grid meter has changed its power since the last cycle.</param>
    /// <param name="gridPower">The sum of the grid meters in W, or null when one is missing.</param>
    /// <param name="confirmedAt">When all grid meters have reported last, or null when one is missing.</param>
    /// <param name="batteries">The power of every battery, 0 for one that rests.</param>
    /// <param name="isLoadOnSurplus">Whether a load has <see cref="LoadPowerReading.RunsOnSurplus"/>.</param>
    public bool IsTooLong(
        DateTimeOffset now, bool hasGridChanged, decimal? gridPower, DateTimeOffset? confirmedAt, LiveValue[] batteries, bool isLoadOnSurplus)
    {
        var isBatteryWorking = Array.Exists(batteries, battery => battery.Value is not (null or 0m));
        var isBalanced = isBatteryWorking && gridPower is > -BalancedGridPower and < BalancedGridPower;

        // A time after now is from before the clock was set back.
        if (hasGridChanged || !isLoadOnSurplus || isBalanced || _since > now)
        {
            _since = now;
        }

        var maximum = batteries.Length > 0 && !isBatteryWorking ? MaximumDurationWithIdleBattery : MaximumDuration;
        return confirmedAt >= _since + maximum;
    }
}
