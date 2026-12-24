using System.Collections.Immutable;
using HomeBlaze.Energy.Allocation;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Surplus;

namespace HomeBlaze.Energy.Simulation.Execution;

/// <summary>
/// The circuits of a virtual house. They never carry more than their limit, whether the devices or a manager keep it, because nobody can charge
/// with more in reality either.
/// </summary>
internal sealed class SimulatedCircuits
{
    private const decimal Resolution = 1m;

    private static readonly SurplusResult NoSurplus = new(0m, BatteryRule.NoBattery);

    private readonly ImmutableArray<CircuitInput> _circuits;

    public SimulatedCircuits(SimulationOptions options)
    {
        // The allocation leaves a limit that the devices keep to them, but here it takes their place.
        _circuits = [.. options.Circuits.Select(circuit => circuit with { IsEnforcedByDevices = false })];
    }

    /// <summary>
    /// Reduces the powers of the cars to what the circuits can carry. Cars share evenly, and what one of them does not draw goes to the others.
    /// When not all of them get the minimum power of their charger, those that are plugged in longest charge first.
    /// </summary>
    /// <param name="now">Start of the step.</param>
    /// <param name="loads">The loads, with the number of phases of their cars.</param>
    /// <param name="pluggedInAt">When the car of each load was plugged in, null without a car.</param>
    /// <param name="powers">Power in W per load that the car would draw without circuits, and after the call the power it can draw.</param>
    public void Limit(
        DateTimeOffset now, ReadOnlySpan<SimulatedLoad> loads, ReadOnlySpan<DateTimeOffset?> pluggedInAt, Span<decimal> powers)
    {
        if (_circuits.IsEmpty || !powers.ContainsAnyExcept(0m))
        {
            return;
        }

        var inputs = ImmutableArray.CreateBuilder<LoadInput>(powers.Length);
        for (var index = 0; index < powers.Length; index++)
        {
            inputs.Add(CreateInput(loads[index], powers[index], pluggedInAt[index]));
        }

        var decisions = Allocator.Allocate(now, NoSurplus, inputs.MoveToImmutable(), _circuits);
        for (var index = 0; index < powers.Length; index++)
        {
            powers[index] = decisions[index].Setpoint.Power;
        }
    }

    // Fast and not Normal, because its setpoint always contains the power.
    private static LoadInput CreateInput(SimulatedLoad load, decimal power, DateTimeOffset? pluggedInAt)
    {
        var input = load.CreateInput(FlexibleLoadMode.Fast, power > 0m, power, new LoadState { ReadySince = pluggedInAt }) with { Priority = 1 };
        return power > 0m
            ? input with { PowerModel = new ContinuousPowerModel(Math.Min(load.PowerModel.MinimumPower, power), power, Resolution, load.PowerModel.Phases) }
            : input;
    }
}
