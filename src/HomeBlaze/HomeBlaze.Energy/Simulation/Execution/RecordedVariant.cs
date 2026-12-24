using HomeBlaze.Energy.Simulation.House;
using HomeBlaze.Energy.Simulation.Recording;
using HomeBlaze.Energy.Simulation.Recording.Steps;
using HomeBlaze.Energy.Surplus;

namespace HomeBlaze.Energy.Simulation.Execution;

/// <summary>
/// The real house, read from a timeline.
/// </summary>
internal sealed class RecordedVariant(HouseTimeline timeline, BatteryOptions? battery, VariantState state)
{
    private readonly decimal _batteryCapacity = battery?.Capacity ?? 0m;
    private readonly decimal[] _powers = [.. state.Powers];
    private SiteReading? _reading = state.Reading;
    private VirtualHouse? _house = state.House;

    /// <summary>
    /// The state to continue from.
    /// </summary>
    public VariantState State => new(_house, _reading, [.. _powers]);

    /// <summary>
    /// Power in W per load in the last step, as the chargers reported it.
    /// </summary>
    public ReadOnlySpan<decimal> Powers => _powers;

    /// <summary>
    /// Reads a covered step. Its flows do not balance exactly, because they come from different meters.
    /// </summary>
    /// <param name="index">The index of the step in the timeline.</param>
    /// <param name="recorded">The values of the step.</param>
    /// <param name="batteryChange">Energy in Wh by which the stored energy of the battery changes.</param>
    public HouseStep Step(int index, in RecordedStep recorded, out decimal batteryChange)
    {
        var loadPower = recorded.BaseLoad;
        for (var loadIndex = 0; loadIndex < _powers.Length; loadIndex++)
        {
            // A charger can report slightly less than 0 while it is idle.
            _powers[loadIndex] = Math.Max(0m, timeline.GetChargingPower(loadIndex, index));
            loadPower += _powers[loadIndex];
        }

        batteryChange = (recorded.BatteryLevel - (_reading?.BatteryLevel ?? recorded.BatteryLevel)) * _batteryCapacity;
        _reading = new SiteReading(recorded.GridPower, recorded.BatteryPower, recorded.BatteryLevel);
        return new HouseStep(recorded.GridPower, recorded.BatteryPower, recorded.BatteryLevel, recorded.PvPower, loadPower);
    }

    /// <summary>
    /// Replays the last step in a virtual house, whose cars charge exactly as the real ones. Only its battery and its grid are simulated, so its distance
    /// from the real house is the error of the model.
    /// </summary>
    /// <param name="recorded">The values of the step.</param>
    /// <param name="loadPower">The consumption of the real house in W.</param>
    /// <param name="duration">The length of the step.</param>
    /// <param name="batteryChange">Energy in Wh by which the stored energy of the battery changes.</param>
    public HouseStep Replay(in RecordedStep recorded, decimal loadPower, TimeSpan duration, out decimal batteryChange)
    {
        var house = _house ?? new VirtualHouse(battery, Math.Clamp(recorded.BatteryLevel, 0m, 1m));
        var next = house.Step(recorded.PvPower, loadPower, duration, out var step);
        batteryChange = (next.BatteryLevel - house.BatteryLevel) * _batteryCapacity;
        _house = next;
        return step;
    }

    /// <summary>
    /// Passes a step that is not covered. What the battery gains or loses meanwhile does not count, as in the simulated houses.
    /// </summary>
    public void SkipStep() => _reading = null;
}
