using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Surplus;

namespace HomeBlaze.Energy.Allocation;

/// <summary>
/// Keeps the loads on surplus as they are while it is not known what one of them draws after a command. A setpoint calculated from an assumed power would
/// be wrong by what the load really draws less or more, and the next reading would correct it back, again and again.
/// </summary>
internal static class SettlingRule
{
    /// <summary>Gets until when the loads must be held at the latest, or null when all of them have settled.</summary>
    public static DateTimeOffset? FindEnd(DateTimeOffset now, ReadOnlySpan<ActiveLoad> loads)
    {
        DateTimeOffset? end = null;
        foreach (var load in loads)
        {
            if (load.Input.SettlingUntil is { } until && until > now && !(until <= end))
            {
                end = until;
            }
        }

        return end;
    }

    /// <summary>Sets the run decision and the power of every load to what they were, as far as the circuits have room.</summary>
    /// <param name="now">The time of the cycle.</param>
    /// <param name="loads">The loads with <see cref="LoadInput.FollowsSurplus"/> in their order.</param>
    /// <param name="settlingUntil">When they are decided again at the latest.</param>
    public static void Hold(DateTimeOffset now, ReadOnlySpan<ActiveLoad> loads, DateTimeOffset settlingUntil)
    {
        foreach (var load in loads)
        {
            var run = Decide(now, load, settlingUntil);
            load.Run = run with { State = run.State with { DelaysHeldAt = now } };
            if (run.Runs)
            {
                load.StartAtMinimum();
            }
        }

        foreach (var load in loads)
        {
            if (load.Run.Runs)
            {
                var power = GetLastPower(load);
                load.SettleAt(load.FitsCircuits(power) ? power : load.Model.MinimumPower);
            }
        }
    }

    private static LoadRunDecision Decide(DateTimeOffset now, ActiveLoad load, DateTimeOffset settlingUntil)
    {
        // As if the minimum power was still covered or not as it was when the surplus was last known.
        var state = load.State;
        var isCovered = state.IsRunning ? state.DeficitSince is null : state.SurplusSince is not null;
        var fitsCircuits = load.FitsCircuits(load.Model.MinimumPower);
        var run = LoadRunRule.Decide(now, load, BatteryRule.NoBattery, isCovered ? decimal.MaxValue : decimal.MinValue);
        if (run.Runs == state.IsRunning || !fitsCircuits)
        {
            return run;
        }

        var kind = state.IsRunning ? LoadReasonKind.StoppingSoon : LoadReasonKind.StartingSoon;
        return new LoadRunDecision(state.IsRunning, new LoadReason(kind, settlingUntil), state);
    }

    // A load that comes from mode Normal, or whose power model has changed, cannot keep its power.
    private static decimal GetLastPower(ActiveLoad load) => load.State.Setpoint is { Kind: LoadSetpointKind.Power, Power: var power }
        ? load.Model.RoundDown(power)
        : load.Model.MinimumPower;
}
