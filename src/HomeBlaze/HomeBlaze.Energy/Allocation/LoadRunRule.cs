using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Surplus;

namespace HomeBlaze.Energy.Allocation;

/// <summary>
/// Decides whether a ready load in mode Optimize runs, from what covers its minimum power, from the room in its circuits and from its delays.
/// </summary>
internal static class LoadRunRule
{
    /// <param name="now">The time of the cycle.</param>
    /// <param name="load">The load.</param>
    /// <param name="batteryRule">What the battery allows.</param>
    /// <param name="remaining">What in W is left of the surplus for the load.</param>
    public static LoadRunDecision Decide(DateTimeOffset now, ActiveLoad load, BatteryRule batteryRule, decimal remaining) =>
        load.State.IsRunning
            ? DecideRunning(now, load, batteryRule, remaining)
            : DecideWaiting(now, load, batteryRule, remaining);

    private static LoadRunDecision DecideRunning(DateTimeOffset now, ActiveLoad load, BatteryRule batteryRule, decimal remaining)
    {
        var (options, state) = (load.Input.Options, load.State);
        var isBatteryAvailable = batteryRule is BatteryRule.KeepsLoadsRunning or BatteryRule.StartsLoads;
        var coverage = GetCoverage(load, remaining, isBatteryAvailable, load.Input.Allowance);
        if (!load.FitsCircuits(load.Model.MinimumPower))
        {
            // No delay applies, because the circuit would be overloaded meanwhile.
            var isLimitedByCircuit = coverage is not null || options.WhenNoSurplus == WhenNoSurplus.Minimum;
            var reason = new LoadReason(isLimitedByCircuit ? LoadReasonKind.LimitedByCircuit : LoadReasonKind.WaitingForSurplus);
            return new LoadRunDecision(false, reason, state with { SurplusSince = null, DeficitSince = null });
        }

        if (coverage is not null)
        {
            return new LoadRunDecision(true, new LoadReason(coverage.Value), state with { SurplusSince = null, DeficitSince = null });
        }

        var deficitSince = state.DeficitSince ?? now;
        state = state with { SurplusSince = null, DeficitSince = deficitSince };
        if (options.WhenNoSurplus == WhenNoSurplus.Minimum)
        {
            return new LoadRunDecision(true, new LoadReason(LoadReasonKind.KeptAtMinimum), state);
        }

        var stopDelayEnd = deficitSince + options.StopDelay;
        var minimumOnTimeEnd = state.SwitchedAt + options.MinimumOnTime;
        var (kind, end) = minimumOnTimeEnd > stopDelayEnd
            ? (LoadReasonKind.KeptRunning, minimumOnTimeEnd.Value)
            : (LoadReasonKind.StoppingSoon, stopDelayEnd);

        return now < end
            ? new LoadRunDecision(true, new LoadReason(kind, end), state)
            : new LoadRunDecision(false, new LoadReason(LoadReasonKind.WaitingForSurplus), state with { DeficitSince = null });
    }

    private static LoadRunDecision DecideWaiting(DateTimeOffset now, ActiveLoad load, BatteryRule batteryRule, decimal remaining)
    {
        var (options, state) = (load.Input.Options, load.State);
        // The allowance only keeps a load running.
        var isCovered = GetCoverage(load, remaining, batteryRule == BatteryRule.StartsLoads, allowance: 0m) is not null;
        var fitsCircuits = load.FitsCircuits(load.Model.MinimumPower);

        // The delay needs both without interruption. Otherwise a circuit that fluctuates around its limit would start and stop the load all the time.
        state = state with { SurplusSince = isCovered && fitsCircuits ? state.SurplusSince ?? now : null, DeficitSince = null };

        if (!isCovered && options.WhenNoSurplus != WhenNoSurplus.Minimum)
        {
            return new LoadRunDecision(false, new LoadReason(LoadReasonKind.WaitingForSurplus), state);
        }

        if (!fitsCircuits)
        {
            return new LoadRunDecision(false, new LoadReason(LoadReasonKind.LimitedByCircuit), state);
        }

        var delay = GetStartDelay(now, options, state);
        return now < delay.Until
            ? new LoadRunDecision(false, delay, state)
            : DecideRunning(now, load, batteryRule, remaining);
    }

    /// <summary>The delay that holds back a load that could start, and its end, which can be over.</summary>
    private static LoadReason GetStartDelay(DateTimeOffset now, LoadOptions options, LoadState state)
    {
        // With WhenNoSurplus.Minimum the load needs no surplus to start, so only the minimum off time holds it back.
        var startDelayEnd = options.WhenNoSurplus == WhenNoSurplus.Minimum ? now : (state.SurplusSince ?? now) + options.StartDelay;
        var minimumOffTimeEnd = state.SwitchedAt + options.MinimumOffTime;
        return minimumOffTimeEnd > startDelayEnd
            ? new LoadReason(LoadReasonKind.WaitingAfterStop, minimumOffTimeEnd)
            : new LoadReason(LoadReasonKind.StartingSoon, startDelayEnd);
    }

    /// <summary>What covers the minimum power, or null when nothing does. The battery comes before the grid, because it supplies the gap first.</summary>
    private static LoadReasonKind? GetCoverage(ActiveLoad load, decimal remaining, bool isBatteryAvailable, decimal allowance)
    {
        var minimum = load.Model.MinimumPower;
        if (remaining >= minimum)
        {
            return LoadReasonKind.OnSurplus;
        }

        if (isBatteryAvailable)
        {
            return LoadReasonKind.OnBattery;
        }

        return remaining + allowance >= minimum ? LoadReasonKind.OnGridAllowance : null;
    }
}
