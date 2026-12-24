using System.Collections.Immutable;
using HomeBlaze.Energy.Allocation.Circuits;
using HomeBlaze.Energy.Allocation.Inputs;

namespace HomeBlaze.Energy.Control.Circuits;

/// <summary>
/// Keeps circuits that only the manager protects within their limits while the devices do not follow their setpoints yet. The allocation only counts setpoints.
/// </summary>
internal static class CircuitGuard
{
    /// <summary>
    /// Adds what loads draw more than the allocation knows of to the circuits, so that the other loads are reduced.
    /// </summary>
    /// <param name="circuits">The circuits.</param>
    /// <param name="excesses">The circuit, the phases and the power in W of each load.</param>
    public static ImmutableArray<CircuitInput> AddExcess(
        ImmutableArray<CircuitInput> circuits, IEnumerable<(string? Circuit, int Phases, decimal Power)> excesses)
    {
        foreach (var (name, phases, power) in excesses)
        {
            if (power > 0m && FindGuarded(circuits, name) is { } guarded)
            {
                // The power counts on three phases, so that of one phase must count three times for the current.
                circuits = circuits.Replace(guarded, guarded with { UnmanagedPower = guarded.UnmanagedPower + power * (3 / phases) });
            }
        }

        return circuits;
    }

    /// <summary>
    /// Finds the loads whose setpoint must not rise yet, because the circuit has no room before others have followed theirs.
    /// </summary>
    /// <param name="circuits">The circuits.</param>
    /// <param name="loads">The loads, those that may rise first at the start.</param>
    /// <param name="setpoints">The new setpoint of each load in W.</param>
    /// <returns>For each load whether it must wait.</returns>
    public static bool[] FindWaiting(ImmutableArray<CircuitInput> circuits, IReadOnlyList<CircuitLoad> loads, IReadOnlyList<decimal> setpoints)
    {
        var waiting = new bool[loads.Count];
        if (circuits.IsEmpty)
        {
            return waiting;
        }

        var tree = new CircuitTree(circuits);
        foreach (var load in loads)
        {
            Take(tree, load, load.PossiblePower);
        }

        for (var index = 0; index < loads.Count; index++)
        {
            var load = loads[index];
            var rise = setpoints[index] - load.PossiblePower;
            if (rise <= 0m)
            {
                continue;
            }

            waiting[index] = !HasRoom(tree, load, rise);
            if (!waiting[index])
            {
                Take(tree, load, rise);
            }
        }

        return waiting;
    }

    private static CircuitInput? FindGuarded(ImmutableArray<CircuitInput> circuits, string? name)
    {
        var circuit = circuits.FirstOrDefault(circuit => circuit.Name == name);
        while (circuit is { IsEnforcedByDevices: true })
        {
            circuit = circuits.FirstOrDefault(parent => parent.Name == circuit.Parent);
        }

        return circuit;
    }

    private static bool HasRoom(CircuitTree tree, CircuitLoad load, decimal rise)
    {
        for (var circuit = tree.FindCircuit(load.Circuit); circuit is not null; circuit = circuit.Parent)
        {
            if (!circuit.IsEnforcedByDevices && !circuit.CanTake(rise, load.Phases))
            {
                return false;
            }
        }

        return true;
    }

    private static void Take(CircuitTree tree, CircuitLoad load, decimal power)
    {
        for (var circuit = tree.FindCircuit(load.Circuit); circuit is not null; circuit = circuit.Parent)
        {
            circuit.Take(power, load.Phases);
        }
    }
}
