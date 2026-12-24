using System.Collections.Immutable;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Tests.Testing;

/// <summary>
/// The circuits of a random site, with a check of their limits that calculates in A per phase.
/// </summary>
internal sealed class RandomCircuits
{
    private const decimal Voltage = 230m;
    private const decimal Tolerance = 0.000001m;

    private RandomCircuits(ImmutableArray<CircuitInput> circuits)
    {
        Current = circuits;
    }

    /// <summary>The circuits of the current cycle.</summary>
    public ImmutableArray<CircuitInput> Current { get; private set; }

    /// <summary>A house with two circuits below it, one of them with a circuit of its own, and random limits.</summary>
    public static RandomCircuits Create(Random random) => new(
    [
        CreateCircuit(random, "House", null, 60),
        CreateCircuit(random, "First", "House", 30),
        CreateCircuit(random, "Second", "House", 30),
        CreateCircuit(random, "Nested", "First", 20)
    ]);

    public static RandomCircuits CreateWithoutLimit() => new(
    [
        new CircuitInput("House", null, null, null, IsEnforcedByDevices: false, 500m),
        new CircuitInput("First", "House", null, null, IsEnforcedByDevices: true, 0m)
    ]);

    /// <summary>Connects every load to one of the circuits or to none.</summary>
    public LoadInput[] Connect(Random random, LoadInput[] loads) =>
        [.. loads.Select(load => load with { Circuit = random.Next(6) == 0 ? null : Current[random.Next(Current.Length)].Name })];

    /// <summary>Changes what the other consumers draw, and sometimes a limit.</summary>
    public void Change(Random random) => Current =
    [
        .. Current.Select(circuit => circuit with
        {
            UnmanagedPower = random.Next(4) == 0 ? random.Next(0, 5000) : circuit.UnmanagedPower,
            MaximumCurrent = random.Next(50) == 0 ? random.Next(0, 40) : circuit.MaximumCurrent
        })
    ];

    /// <summary>
    /// Finds a limit that the devices do not keep and that the loads exceed, also by only the loads in mode Optimize where the devices keep it.
    /// </summary>
    public string? FindOverload(ImmutableArray<(LoadInput Load, LoadDecision Decision)> results) => Current
        .Where(circuit => results.Any(result => IsLimitedBy(result.Load, circuit) && GetPower(circuit, result.Load, result.Decision) > 0))
        .Where(circuit => !HasRoom(circuit, results))
        .Select(circuit => $"The limit of {circuit.Name} is exceeded.")
        .FirstOrDefault();

    /// <summary>Finds a load that has a circuit as reason although all its circuits have room for its next step, or for its minimum while it is off.</summary>
    public string? FindUnusedRoom(ImmutableArray<(LoadInput Load, LoadDecision Decision)> results, ImmutableHashSet<string> heldIds) => results
        .Where(result => result.Decision.Reason.Kind == LoadReasonKind.LimitedByCircuit && !heldIds.Contains(result.Load.Id))
        .Where(result =>
        {
            var power = result.Decision.Setpoint.Power;
            var next = power > 0 ? result.Load.PowerModel!.RoundUp(power + 0.001m) : result.Load.PowerModel!.MinimumPower;
            return Current
                .Where(circuit => IsLimitedBy(result.Load, circuit))
                .All(circuit => HasRoom(circuit, results, next - power, result.Load.PowerModel.Phases));
        })
        .Select(result => $"{result.Load.Id} is not limited by a circuit.")
        .FirstOrDefault();

    private static CircuitInput CreateCircuit(Random random, string name, string? parent, int largestCurrent) => new(
        name,
        parent,
        MaximumPower: random.Next(3) == 0 ? random.Next(0, 30000) : null,
        MaximumCurrent: random.Next(3) > 0 ? random.Next(6, largestCurrent) : null,
        IsEnforcedByDevices: random.Next(3) == 0,
        UnmanagedPower: 0m);

    /// <summary>Whether all loads of the circuit fit, together with an extra power in W on the given number of phases.</summary>
    private bool HasRoom(
        CircuitInput circuit, ImmutableArray<(LoadInput Load, LoadDecision Decision)> results, decimal extraPower = 0m, int extraPhases = 3)
    {
        var members = results.Where(result => IsIn(result.Load.Circuit, circuit)).ToArray();
        var unmanaged = Current.Where(other => IsIn(other.Name, circuit)).Sum(other => other.UnmanagedPower);
        var power = unmanaged + extraPower + members.Sum(result => GetPower(circuit, result.Load, result.Decision));
        var current = unmanaged / 3 / Voltage + extraPower / extraPhases / Voltage +
            members.Sum(result => GetPower(circuit, result.Load, result.Decision) / (result.Load.PowerModel?.Phases ?? 3) / Voltage);

        return (power - circuit.MaximumPower ?? 0m) <= Tolerance && (current - circuit.MaximumCurrent ?? 0m) <= Tolerance;
    }

    private static decimal GetPower(CircuitInput circuit, LoadInput load, LoadDecision decision)
    {
        var power = decision.Setpoint.Kind == LoadSetpointKind.Normal ? load.PowerModel!.MaximumPower : decision.Setpoint.Power;
        return circuit.IsEnforcedByDevices && decision.State.MeasuredDraw is { } draw ? Math.Min(draw, power) : power;
    }

    /// <summary>Whether the allocation must keep the limit for the load: everywhere in mode Optimize, otherwise only where the devices do not.</summary>
    private bool IsLimitedBy(LoadInput load, CircuitInput circuit) =>
        IsIn(load.Circuit, circuit) && (!circuit.IsEnforcedByDevices || load.Mode == FlexibleLoadMode.Optimize);

    private bool IsIn(string? name, CircuitInput circuit) =>
        name is not null && (name == circuit.Name || IsIn(Current.Single(other => other.Name == name).Parent, circuit));
}
