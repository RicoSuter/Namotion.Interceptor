using System.Collections.Immutable;
using System.Runtime.InteropServices;
using HomeBlaze.Energy.Allocation;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Surplus;

namespace HomeBlaze.Energy.Simulation.Execution;

/// <summary>
/// Decides the setpoints of all loads of a virtual house for a step, one decision per load in the same order.
/// </summary>
internal static class ChargingDecisions
{
    /// <summary>
    /// A house without a manager: every car gets full power from its plug in until it is full. How cars share a circuit is not decided here.
    /// </summary>
    public static ImmutableArray<LoadDecision> ChargeAtOnce(ReadOnlySpan<LoadObservation> loads)
    {
        var decisions = ImmutableArray.CreateBuilder<LoadDecision>(loads.Length);
        foreach (var load in loads)
        {
            var (setpoint, reason) = load.IsPluggedIn ? (LoadSetpoint.Normal, LoadReasonKind.Normal) : (LoadSetpoint.Off, LoadReasonKind.NotReady);
            decisions.Add(new LoadDecision(load.Load.Charger.Id, setpoint, new LoadReason(reason), load.State));
        }

        return decisions.MoveToImmutable();
    }

    /// <summary>
    /// A house with the energy manager, which gives the surplus to the cars.
    /// </summary>
    /// <param name="options">The options of the simulation.</param>
    /// <param name="now">Start of the step.</param>
    /// <param name="reading">The grid and battery of the step before.</param>
    /// <param name="loads">The loads, in the order of the options.</param>
    public static ImmutableArray<LoadDecision> Manage(SimulationOptions options, DateTimeOffset now, SiteReading reading, ReadOnlySpan<LoadObservation> loads)
    {
        var inputs = new LoadInput[loads.Length];
        var loadPowerOnSurplus = 0m;
        for (var index = 0; index < loads.Length; index++)
        {
            var (load, isPluggedIn, power, state, level, requestsFastPower) = loads[index];
            inputs[index] = load.CreateInput(load.Mode, isPluggedIn, power, state, level, requestsFastPower);
            loadPowerOnSurplus += inputs[index].FollowsSurplus ? power : 0m;
        }

        var surplus = SurplusCalculator.Calculate(reading, options.Site, loadPowerOnSurplus);
        return Allocator.Allocate(now, surplus, ImmutableCollectionsMarshal.AsImmutableArray(inputs), options.Circuits);
    }
}
