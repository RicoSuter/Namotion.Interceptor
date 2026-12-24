using System.Globalization;
using HomeBlaze.Energy.Site.Reading.Values;

namespace HomeBlaze.Energy.Site.Reading.Meters;

/// <summary>
/// Notices a grid meter whose device still reports, but always the same power: when it shows nothing of a change of the loads, or when loads have been
/// running on surplus for long meanwhile. The surplus would otherwise stay wrong for good, whatever the loads draw.
/// </summary>
/// <remarks>It remembers what it has seen, so it must see every cycle.</remarks>
internal sealed class FrozenMeterRule
{
    // A home battery that rests but is awake reports what it uses itself: 57 to 110 W for hours in real recordings.
    private const decimal MaximumRestPower = 120m;

    private readonly LoadChangeRule _loadChangeRule = new();
    private readonly StandstillRule _standstillRule = new();
    private readonly List<LiveValue> _grid = [];
    private readonly List<LiveValue> _batteries = [];
    private string? _problem;

    /// <summary>
    /// Takes the next readings.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <param name="loads">The readings of all loads by name.</param>
    /// <param name="grid">The power of every grid meter.</param>
    /// <param name="gridPower">The sum of the grid meters in W with their signs, or null when one is missing.</param>
    /// <param name="batteries">The power of every battery.</param>
    /// <returns>What is wrong with the grid meters until one of them changes, as the end of a sentence that begins with the meter, or null.</returns>
    public string? FindProblem(
        DateTimeOffset now, IReadOnlyDictionary<string, LoadPowerReading> loads, LiveValue[] grid, decimal? gridPower, LiveValue[] batteries)
    {
        var hasGridChanged = HasChanged(grid, _grid);
        var usedBatteries = Array.ConvertAll(batteries, IgnoreRestPower);
        var hasBatteryChanged = HasChanged(usedBatteries, _batteries);
        var confirmedAt = gridPower is null ? null : grid.Min(meter => meter.ConfirmedAt);

        // Both must see every cycle.
        var change = _loadChangeRule.FindChange(now, loads, hasGridChanged || hasBatteryChanged, confirmedAt);
        var isTooLong = _standstillRule.IsTooLong(
            now, hasGridChanged, gridPower, confirmedAt, usedBatteries, loads.Values.Any(load => load.RunsOnSurplus));

        _problem = (hasGridChanged ? null : _problem) ?? Describe(change, isTooLong);
        return _problem;
    }

    // The longer limit with an idle battery has the same text, so that it stays the same when the battery begins to work.
    private static string? Describe(decimal? change, bool isTooLong) => (change, isTooLong) switch
    {
        ({ } power, _) => string.Create(
            CultureInfo.InvariantCulture, $"does not react to a change of {Math.Abs(power) / 1000m:0.0} kW, so it seems to stand still"),
        (_, true) => "shows exactly the same value for more than 10 minutes, so it seems to stand still",
        _ => null
    };

    // Also without the time, because a jitter of its own consumption is no change.
    private static LiveValue IgnoreRestPower(LiveValue battery) =>
        battery.Value is >= -MaximumRestPower and <= MaximumRestPower ? battery with { Value = 0m, WrittenAt = null } : battery;

    private static bool HasChanged(LiveValue[] values, List<LiveValue> lastValues)
    {
        var hasChanged = false;
        for (var index = 0; index < values.Length; index++)
        {
            if (index == lastValues.Count)
            {
                lastValues.Add(new LiveValue());
            }

            var (value, last) = (values[index], lastValues[index]);
            hasChanged |= IsChange(value, last);
            lastValues[index] = new LiveValue { Value = value.Value ?? last.Value, WrittenAt = value.WrittenAt ?? last.WrittenAt };
        }

        return hasChanged;
    }

    // What is unknown is no change: a device that was offline for a moment can still show its old value. The time also shows a change that was undone since
    // the last cycle. It is only compared with the last one, because the clocks of the devices can differ.
    private static bool IsChange(LiveValue value, LiveValue last) =>
        (value.Value is { } power && power != last.Value) || (value.WrittenAt is { } writtenAt && writtenAt != last.WrittenAt);
}
