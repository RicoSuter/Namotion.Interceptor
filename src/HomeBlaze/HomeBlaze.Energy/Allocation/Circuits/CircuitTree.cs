using System.Collections.Immutable;
using HomeBlaze.Energy.Allocation.Inputs;

namespace HomeBlaze.Energy.Allocation.Circuits;

/// <summary>
/// The valid circuits of one allocation, in which the other consumers have already taken their power.
/// </summary>
internal sealed class CircuitTree
{
    private readonly Dictionary<string, Circuit> _circuits;

    /// <exception cref="ArgumentException">A name repeats, a parent is unknown or a circuit is its own parent.</exception>
    public CircuitTree(ImmutableArray<CircuitInput> inputs)
    {
        _circuits = new Dictionary<string, Circuit>(inputs.Length, StringComparer.Ordinal);
        foreach (var input in inputs)
        {
            if (!_circuits.TryAdd(input.Name, new Circuit(input)))
            {
                throw new ArgumentException($"The circuit name '{input.Name}' is not unique.", nameof(inputs));
            }
        }

        ConnectParents(inputs);
        TakeUnmanagedPowers(inputs);
    }

    /// <summary>The circuit of a load, or null when it is connected to none.</summary>
    /// <exception cref="ArgumentException">The circuit is unknown.</exception>
    public Circuit? GetCircuit(LoadInput load)
    {
        if (load.Circuit is null)
        {
            return null;
        }

        return _circuits.TryGetValue(load.Circuit, out var circuit)
            ? circuit
            : throw new ArgumentException($"The load '{load.Id}' has the unknown circuit '{load.Circuit}'.", nameof(load));
    }

    /// <summary>The circuit with a name, or null for none or an unknown one.</summary>
    public Circuit? FindCircuit(string? name) => name is null ? null : _circuits.GetValueOrDefault(name);

    private void ConnectParents(ImmutableArray<CircuitInput> inputs)
    {
        foreach (var input in inputs)
        {
            if (input.Parent is not null)
            {
                _circuits[input.Name].Parent = _circuits.TryGetValue(input.Parent, out var parent)
                    ? parent
                    : throw new ArgumentException($"The circuit '{input.Name}' has the unknown parent '{input.Parent}'.", nameof(inputs));
            }
        }
    }

    private void TakeUnmanagedPowers(ImmutableArray<CircuitInput> inputs)
    {
        foreach (var input in inputs)
        {
            var depth = 0;
            for (var circuit = _circuits[input.Name]; circuit is not null; circuit = circuit.Parent)
            {
                // More steps up than there are circuits can only be a cycle.
                if (++depth > inputs.Length)
                {
                    throw new ArgumentException($"The circuit '{input.Name}' is below a circuit that is its own parent.", nameof(inputs));
                }

                circuit.Take(input.UnmanagedPower, phases: 3);
            }
        }
    }
}
