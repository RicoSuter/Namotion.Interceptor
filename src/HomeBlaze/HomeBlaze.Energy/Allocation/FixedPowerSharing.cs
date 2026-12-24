using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Allocation;

/// <summary>
/// Gives the loads without <see cref="LoadInput.FollowsSurplus"/> their maximum power, or what their circuits have left for them.
/// </summary>
internal static class FixedPowerSharing
{
    /// <summary>
    /// Sets the run decision and the power of every load. A group with the same priority takes all it can use before the next one.
    /// When the minimums of a group do not all fit, the first loads in its order run. Those that run share evenly.
    /// </summary>
    public static void Share(DateTimeOffset now, ReadOnlySpan<ActiveLoad> loads)
    {
        for (var start = 0; start < loads.Length;)
        {
            var end = LoadOrder.GetGroupEnd(loads, start);
            ShareGroup(now, loads[start..end]);
            start = end;
        }
    }

    private static void ShareGroup(DateTimeOffset now, ReadOnlySpan<ActiveLoad> group)
    {
        // Only the circuits limit these loads, so there is enough for the maximum of all of them.
        var available = 0m;
        foreach (var load in group)
        {
            load.Run = Decide(now, load);
            if (load.Run.Runs)
            {
                load.StartAtMinimum();
                load.IsSharing = true;
                available += load.MaximumPower;
            }
        }

        EvenSplit.Split(group, available);
        foreach (var load in group)
        {
            if (load.Run.Runs)
            {
                load.SettleAt(load.Power);
            }
        }
    }

    private static LoadRunDecision Decide(DateTimeOffset now, ActiveLoad load)
    {
        var state = load.State;
        if (!load.FitsCircuits(load.Model.MinimumPower))
        {
            state = state with { IsStoppedByCircuit = state.IsStoppedByCircuit || state.IsRunning };
            return new LoadRunDecision(false, new LoadReason(LoadReasonKind.LimitedByCircuit), state);
        }

        // Without this, a circuit that fluctuates around its limit would switch the load in every cycle.
        if (state.IsStoppedByCircuit && state.SwitchedAt + load.Input.Options.MinimumOffTime is { } end && now < end)
        {
            return new LoadRunDecision(false, new LoadReason(LoadReasonKind.WaitingAfterStop, end), state);
        }

        return new LoadRunDecision(true, new LoadReason(GetReasonOfMode(load.Input)), state with { IsStoppedByCircuit = false });
    }

    private static LoadReasonKind GetReasonOfMode(LoadInput load) => load.Mode switch
    {
        FlexibleLoadMode.Normal => LoadReasonKind.Normal,
        FlexibleLoadMode.Fast => LoadReasonKind.Fast,
        FlexibleLoadMode.Optimize => load.FillLevel is null ? LoadReasonKind.UnknownLevel : LoadReasonKind.BelowMinimumLevel,
        _ => throw new ArgumentOutOfRangeException(nameof(load), load.Mode, "The mode is unknown.")
    };
}
