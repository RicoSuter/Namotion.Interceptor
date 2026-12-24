using System.Collections.Immutable;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Simulation.Recording.RealManager;
using HomeBlaze.Energy.Simulation.Recording.Sources;
using HomeBlaze.Energy.Simulation.Recording.Steps;

namespace HomeBlaze.Energy.Simulation.Recording;

/// <summary>
/// The recorded values of a house in steps of equal length, and the charging sessions in this time. Read by a <see cref="TimelineReader"/>.
/// Steps for which a value is missing are part of the timeline but not covered.
/// </summary>
internal sealed class HouseTimeline
{
    private readonly TimelineValues _values;

    internal HouseTimeline(DateTimeOffset from, TimeSpan step, ImmutableArray<string> chargerIds, TimelineValues values, ImmutableArray<ChargingSession> sessions)
    {
        From = from;
        Step = step;
        ChargerIds = chargerIds;
        _values = values;
        Sessions = sessions;
        ContinueFrom = FindContinuation();
    }

    /// <summary>
    /// Start of the first step.
    /// </summary>
    public DateTimeOffset From { get; }

    /// <summary>
    /// The length of a step.
    /// </summary>
    public TimeSpan Step { get; }

    /// <summary>
    /// The number of steps, covered or not.
    /// </summary>
    public int Count => _values.BaseLoad.Length;

    /// <summary>
    /// The identifiers of the chargers in the order of <see cref="RecordedSources.Chargers"/>.
    /// </summary>
    public ImmutableArray<string> ChargerIds { get; }

    /// <summary>
    /// The sessions of all chargers with a plugged in car in this time, ordered by <see cref="ChargingSession.PluggedInAt"/>.
    /// </summary>
    public ImmutableArray<ChargingSession> Sessions { get; }

    /// <summary>
    /// Where a later read has to start to continue this one: at the plug in of the first session that is still open, or before it at the one
    /// of a session that overlaps it, otherwise at the end of this time. The sessions plugged in before are final, and the later read
    /// contains all others completely.
    /// </summary>
    public DateTimeOffset ContinueFrom { get; }

    /// <summary>
    /// Why steps are not covered.
    /// </summary>
    internal MissingValues MissingValues { get; init; } = new(0, 0);

    /// <summary>
    /// What the energy manager has really done, or null when it is not used.
    /// </summary>
    internal ControlValues? Control { get; init; }

    /// <summary>
    /// Gets the values of a step.
    /// </summary>
    /// <param name="index">The index of the step, from 0 to below <see cref="Count"/>.</param>
    /// <param name="step">The values, or the default when the step is not covered.</param>
    /// <returns>True when the step is covered, so grid, production, all batteries and the power of all chargers are known.</returns>
    public bool TryGetStep(int index, out RecordedStep step)
    {
        if (!_values.IsCovered(index))
        {
            step = default;
            return false;
        }

        step = new RecordedStep(
            (decimal)_values.GridPower[index],
            (decimal)Math.Max(0d, _values.PvPower[index]),
            (decimal)_values.BatteryPower[index],
            (decimal)_values.BatteryLevel[index],
            (decimal)Math.Max(0d, _values.BaseLoad[index]));
        return true;
    }

    /// <summary>
    /// Gets the powers in W by which the PV power and the base load of a covered step are below 0, for which <see cref="TryGetStep"/> returns 0.
    /// The negative PV power is part of the base load, because an inverter without sun draws power.
    /// </summary>
    public (decimal PvPower, decimal BaseLoad) GetNegativePower(int index) => _values.GetNegativePower(index);

    /// <summary>
    /// Gets the recorded charging power in W of a covered step that belongs to a session of the charger. Other power stays in the base load.
    /// </summary>
    /// <param name="chargerIndex">The index of the charger in <see cref="ChargerIds"/>.</param>
    /// <param name="index">The index of the step, from 0 to below <see cref="Count"/>.</param>
    /// <exception cref="InvalidOperationException">The step is not covered.</exception>
    public decimal GetChargingPower(int chargerIndex, int index) => _values.IsCovered(index)
        ? (decimal)_values.ChargingPower[chargerIndex][index]
        : throw new InvalidOperationException($"The step at {From + index * Step:O} is not covered.");

    /// <summary>
    /// Gets whether the energy manager controlled the loads in a step, or null when this is not known.
    /// </summary>
    public bool? IsControlling(int index) => GetKnown(Control?.IsControlling, index) is { } value ? value != 0d : null;

    /// <summary>
    /// Gets whether another energy manager controlled a charger in a step, or null when this is not known.
    /// </summary>
    public bool? IsSteeredByOther(int chargerIndex, int index) =>
        GetKnown(Control?.Loads[chargerIndex].IsSteeredByOther, index) is { } value ? value != 0d : null;

    /// <summary>
    /// Gets the mode of the load of a charger in a step, or null when it is not known.
    /// </summary>
    public FlexibleLoadMode? GetMode(int chargerIndex, int index) => (FlexibleLoadMode?)GetKnown(Control?.Loads[chargerIndex].Modes, index);

    /// <summary>
    /// Gets the power in W that the energy manager, or another one, asked of a charger in a step, or null when the charger ran by itself.
    /// </summary>
    public decimal? GetRequestedPower(int chargerIndex, int index) => (decimal?)GetKnown(Control?.Loads[chargerIndex].RequestedPowers, index);

    /// <summary>
    /// Gets why it was asked for this power, or null without a reason.
    /// </summary>
    public LoadReasonKind? GetReason(int chargerIndex, int index) => (LoadReasonKind?)GetKnown(Control?.Loads[chargerIndex].Reasons, index);

    /// <summary>
    /// Gets whether an energy manager kept a charger off in a step, or may have done it, so that it says nothing about the car that it does not charge.
    /// </summary>
    public bool IsHeldOff(int chargerIndex, int index) =>
        GetRequestedPower(chargerIndex, index) is 0m || Control?.Loads[chargerIndex].HasUnknownRequest[index] == true;

    private static double? GetKnown(double[]? values, int index) => values?[index] is { } value && !double.IsNaN(value) ? value : null;

    private DateTimeOffset FindContinuation()
    {
        var continuation = From + Count * Step;
        foreach (var session in Sessions.Reverse())
        {
            if (session.UnpluggedAt is not { } unpluggedAt || unpluggedAt > continuation)
            {
                continuation = session.PluggedInAt;
            }
        }

        return continuation;
    }
}
