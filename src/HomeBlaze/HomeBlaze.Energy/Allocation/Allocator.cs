using System.Collections.Immutable;
using System.Runtime.InteropServices;
using HomeBlaze.Energy.Allocation.Circuits;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Surplus;

namespace HomeBlaze.Energy.Allocation;

/// <summary>
/// Gives the surplus of a site to its loads, within the limits of their circuits.
/// </summary>
internal static class Allocator
{
    /// <summary>
    /// Decides the setpoint of every load for one cycle. The result depends only on the arguments, and not on the order of the loads or circuits.
    /// </summary>
    /// <remarks>
    /// The order of the decisions:
    /// <list type="number">
    /// <item><description>Loads without <see cref="LoadInput.FollowsSurplus"/> get their maximum power, whatever the surplus.</description></item>
    /// <item><description>Of the loads with <see cref="LoadInput.FollowsSurplus"/>, by priority, those that run get their minimum power.</description></item>
    /// <item><description>Those held by their <see cref="LoadOptions.ChangeInterval"/> keep their power, whatever their priority.</description></item>
    /// <item><description>What remains goes to the groups of loads with the same priority, one after the other, evenly within a group.</description></item>
    /// </list>
    /// While one of the loads with <see cref="LoadInput.FollowsSurplus"/> settles, all of them keep what they have, see <see cref="LoadInput.SettlingUntil"/>.
    /// A load that draws less than it gets takes only what it draws, so the others get what it leaves.
    /// A circuit keeps its loads within its limits at once, whatever their delays are. A load whose minimum power does not fit is off.
    /// A limit that the devices keep does not hold back loads without <see cref="LoadInput.FollowsSurplus"/>.
    /// </remarks>
    /// <param name="now">The time of the cycle.</param>
    /// <param name="surplus">The surplus of the site and what its battery allows.</param>
    /// <param name="loads">The loads, each with the state of its last decision. A default array counts as empty.</param>
    /// <param name="circuits">The circuits of the loads, in any order. Empty or default when nothing but the surplus limits the loads.</param>
    /// <returns>One decision per load, in the order of <paramref name="loads"/>.</returns>
    /// <exception cref="ArgumentException">
    /// Two loads have the same id, two circuits have the same name, the circuit of a load or the parent of a circuit is unknown, or a circuit is its
    /// own parent, also through others.
    /// </exception>
    public static ImmutableArray<LoadDecision> Allocate(
        DateTimeOffset now,
        SurplusResult surplus,
        ImmutableArray<LoadInput> loads,
        ImmutableArray<CircuitInput> circuits)
    {
        ArgumentNullException.ThrowIfNull(surplus);
        loads = loads.IsDefault ? [] : loads;
        circuits = circuits.IsDefault ? [] : circuits;
        ThrowIfAnIdRepeats(loads);
        var circuitTree = new CircuitTree(circuits);

        var decisions = new LoadDecision[loads.Length];
        var fixedLoads = new List<ActiveLoad>();
        var surplusLoads = new List<ActiveLoad>();
        for (var index = 0; index < loads.Length; index++)
        {
            var load = loads[index];
            var circuit = circuitTree.GetCircuit(load);
            if (load is { Mode: not FlexibleLoadMode.Off, IsReady: true, PowerModel: { } model })
            {
                var activeLoad = new ActiveLoad(index, load, model, circuit, now);
                (activeLoad.FollowsSurplus ? surplusLoads : fixedLoads).Add(activeLoad);
            }
            else
            {
                decisions[index] = DecideInactive(now, load);
            }
        }

        // The loads at fixed power come first, because the others only get the room that they leave in the circuits.
        var orderedFixedLoads = CollectionsMarshal.AsSpan(fixedLoads);
        LoadOrder.Sort(orderedFixedLoads);
        FixedPowerSharing.Share(now, orderedFixedLoads);

        var orderedSurplusLoads = CollectionsMarshal.AsSpan(surplusLoads);
        LoadOrder.Sort(orderedSurplusLoads);
        if (SettlingRule.FindEnd(now, orderedSurplusLoads) is { } settlingUntil)
        {
            SettlingRule.Hold(now, orderedSurplusLoads, settlingUntil);
        }
        else
        {
            ShareSurplus(now, orderedSurplusLoads, surplus);
        }

        AddDecisions(now, orderedFixedLoads, decisions);
        AddDecisions(now, orderedSurplusLoads, decisions);
        return ImmutableCollectionsMarshal.AsImmutableArray(decisions);
    }

    private static void ShareSurplus(DateTimeOffset now, ReadOnlySpan<ActiveLoad> loads, SurplusResult surplus)
    {
        var remaining = GiveMinimumPowers(now, loads, surplus);
        PlanWithoutHeldLoads(loads, remaining);
        remaining = ReserveHeldPowers(now, loads, remaining);
        remaining = SettleLoadsThatDrawLess(loads, remaining);
        ShareAboveMinimumPowers(loads, remaining);
    }

    /// <summary>
    /// The first pass: decides which loads run and gives each of them its minimum power.
    /// Returns what remains above what they take for it, below 0 when the surplus does not cover all of them.
    /// </summary>
    private static decimal GiveMinimumPowers(DateTimeOffset now, ReadOnlySpan<ActiveLoad> loads, SurplusResult surplus)
    {
        var remaining = surplus.Surplus;
        foreach (var load in loads)
        {
            load.Run = LoadRunRule.Decide(now, load, surplus.BatteryRule, remaining);
            if (load.Run.Runs)
            {
                var minimum = load.Model.MinimumPower;
                load.StartAtMinimum();
                load.IsCovered = remaining >= minimum;
                load.IsSharing = load.IsCovered;
                remaining -= load.GetTakenPower(minimum);
            }
        }

        return remaining;
    }

    /// <summary>Shares what remains as if no load was held by its change interval, only to know the share of every load.</summary>
    private static void PlanWithoutHeldLoads(ReadOnlySpan<ActiveLoad> loads, decimal remaining)
    {
        ShareAboveMinimumPowers(loads, remaining);
        foreach (var load in loads)
        {
            load.PowerWithoutHeldLoads = load.Power;
            if (load.Run.Runs)
            {
                load.StartAtMinimum();
                load.IsSharing = load.IsCovered;
            }
        }
    }

    /// <summary>
    /// Reserves the power of the covered loads that the change interval keeps at their previous power, whatever their priority.
    /// So a load of a higher priority waits for the end of an interval instead of drawing from the battery or the grid meanwhile.
    /// Returns what remains for the other loads, below 0 when the held loads take more than there was.
    /// </summary>
    private static decimal ReserveHeldPowers(DateTimeOffset now, ReadOnlySpan<ActiveLoad> loads, decimal remaining)
    {
        foreach (var load in loads)
        {
            if (load.IsSharing && LoadChangeRule.IsHeldByInterval(now, load))
            {
                remaining -= load.SettleAt(load.PreviousPower!.Value);
            }
        }

        return remaining;
    }

    /// <summary>
    /// Gives the loads that draw less than their share that share as setpoint, and returns what remains for the other loads.
    /// What held loads take must not lower it: they may take just what such a load leaves, and a load that draws a part of its setpoint
    /// would then leave even more from cycle to cycle.
    /// </summary>
    private static decimal SettleLoadsThatDrawLess(ReadOnlySpan<ActiveLoad> loads, decimal remaining)
    {
        foreach (var load in loads)
        {
            var isDrawCovered = load.GetExtraPower(load.PowerWithoutHeldLoads) <= Math.Max(remaining, 0m);
            if (load.IsSharing && load.State.MeasuredDraw <= load.PowerWithoutHeldLoads && isDrawCovered && load.FitsCircuits(load.PowerWithoutHeldLoads))
            {
                remaining -= load.SettleAt(load.PowerWithoutHeldLoads);
            }
        }

        return remaining;
    }

    /// <summary>The second pass: gives what remains to the groups in the order of their priority. It does not change which loads run.</summary>
    private static void ShareAboveMinimumPowers(ReadOnlySpan<ActiveLoad> loads, decimal remaining)
    {
        for (var start = 0; start < loads.Length;)
        {
            var end = LoadOrder.GetGroupEnd(loads, start);
            remaining = GroupSharing.Share(loads[start..end], remaining);
            start = end;
        }
    }

    private static void AddDecisions(DateTimeOffset now, ReadOnlySpan<ActiveLoad> loads, LoadDecision[] decisions)
    {
        foreach (var load in loads)
        {
            decisions[load.Index] = CreateDecision(now, load.Input, GetSetpoint(load), GetReason(load), UpdateDrawState(now, load));
        }
    }

    private static LoadSetpoint GetSetpoint(ActiveLoad load) => load switch
    {
        { Run.Runs: false } => LoadSetpoint.Off,
        { Input.Mode: FlexibleLoadMode.Normal } when load.Power == load.MaximumPower => LoadSetpoint.Normal,
        _ => LoadSetpoint.OfPower(load.Power)
    };

    /// <summary>
    /// The state after the run decision. A full load that goes off stays known as full, so when it starts again it does not hold back the others.
    /// For another load that starts, the delay until it counts with its draw begins at once, not with its first reading. Otherwise a load that
    /// stops because of it would be off one cycle before a full load is recognized.
    /// </summary>
    private static LoadState UpdateDrawState(DateTimeOffset now, ActiveLoad load) => load switch
    {
        { Run.Runs: false } => load.IsFull ? load.Run.State : load.Run.State.WithoutDraw(),
        { FollowsSurplus: true, State: { IsRunning: false, MeasuredDraw: null } } => load.Run.State with { DrawsLessSince = now },
        _ => load.Run.State
    };

    /// <summary>
    /// The reason of a load after the sharing. That a load draws less says more than what covers its minimum power, which it does not draw,
    /// and more than that a circuit limits it. A circuit does not limit a load at its maximum, which the change interval can hold there although
    /// the circuit leaves its share less. But a reason with an end, such as that the load stops soon, stays.
    /// </summary>
    private static LoadReason GetReason(ActiveLoad load) => load switch
    {
        { Run.Runs: false } or { Run.Reason.Until: not null } => load.Run.Reason,
        { FollowsSurplus: true } when load.State.MeasuredDraw < load.Power => new LoadReason(LoadReasonKind.DrawsLess),
        { IsLimitedByCircuit: true } when load.Power < load.MaximumPower => new LoadReason(LoadReasonKind.LimitedByCircuit),
        _ => load.Run.Reason
    };

    /// <summary>Decides a load that is switched off or cannot run.</summary>
    private static LoadDecision DecideInactive(DateTimeOffset now, LoadInput load)
    {
        var kind = load.Mode == FlexibleLoadMode.Off ? LoadReasonKind.SwitchedOff : LoadReasonKind.NotReady;
        var state = load is { IsReady: true, PowerModel: not null }
            ? load.State.BeginCycle(now).WithoutSurplus().WithoutDraw() with { IsStoppedByCircuit = false }
            : new LoadState();

        return CreateDecision(now, load, LoadSetpoint.Off, new LoadReason(kind), state);
    }

    private static LoadDecision CreateDecision(
        DateTimeOffset now, LoadInput load, LoadSetpoint setpoint, LoadReason reason, LoadState state) =>
        new(load.Id, setpoint, reason, state.WithSetpoint(setpoint, now));

    private static void ThrowIfAnIdRepeats(ImmutableArray<LoadInput> loads)
    {
        for (var index = 1; index < loads.Length; index++)
        {
            for (var other = 0; other < index; other++)
            {
                if (loads[index].Id == loads[other].Id)
                {
                    throw new ArgumentException($"The load id '{loads[index].Id}' is not unique.", nameof(loads));
                }
            }
        }
    }
}
