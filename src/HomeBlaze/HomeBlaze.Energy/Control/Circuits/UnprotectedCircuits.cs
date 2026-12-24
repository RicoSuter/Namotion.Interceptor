using System.Globalization;
using HomeBlaze.Energy.Allocation.Circuits;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Control.Notices;

namespace HomeBlaze.Energy.Control.Circuits;

/// <summary>
/// Finds the circuits that only the manager protects and that can be overloaded now, because it does not control the devices. They count with the limits of
/// their owners. The configuration can be invalid.
/// </summary>
internal static class UnprotectedCircuits
{
    /// <summary>
    /// Whether there is a circuit that only the manager protects. It never does in mode Simulation.
    /// </summary>
    public static bool HasAny(EnergyManager manager) =>
        manager.Mode != EnergyManagerMode.Simulation && manager.Circuits.Values.Any(circuit => circuit is { IsEnforcedByDevices: false });

    /// <summary>
    /// Creates a warning for each circuit that can be overloaded.
    /// </summary>
    /// <param name="circuits">The circuits.</param>
    /// <param name="loads">The loads that nobody limits.</param>
    /// <param name="state">The state of the control.</param>
    /// <param name="voltage">The voltage of a phase in V.</param>
    public static IEnumerable<ControlNotice> Find(
        IReadOnlyDictionary<string, CircuitConfiguration> circuits, IReadOnlyCollection<UncontrolledLoad> loads, ControlState state, decimal voltage) => circuits
            .Where(circuit => circuit.Value is { IsEnforcedByDevices: false })
            .Select(circuit => Find(circuits, circuit.Key, loads, state, voltage))
            .OfType<ControlNotice>();

    private static ControlNotice? Find(
        IReadOnlyDictionary<string, CircuitConfiguration> circuits, string name, IReadOnlyCollection<UncontrolledLoad> loads, ControlState state, decimal voltage)
    {
        var counted = new Dictionary<string, UncontrolledLoad[]>();
        var demand = GetDemand(circuits, name, loads, counted, voltage);
        (decimal Drawn, decimal? Carried)[] limits = [(demand.ThreePhasePower, circuits[name].MaximumCurrent * voltage * 3), (demand.Power, circuits[name].MaximumPower)];
        return Array.Find(limits, limit => limit.Carried >= 0m && limit.Drawn > limit.Carried) is (var drawn, { } carried)
            ? new ControlNotice(ControlNoticeKind.CircuitUnprotected, ControlTexts.CircuitUnprotected(name, drawn, carried, state))
            : null;
    }

    // Each circuit counts once, also when it is below itself by mistake.
    private static CircuitDemand GetDemand(
        IReadOnlyDictionary<string, CircuitConfiguration> circuits,
        string name,
        IReadOnlyCollection<UncontrolledLoad> loads,
        Dictionary<string, UncontrolledLoad[]> counted,
        decimal voltage)
    {
        if (!counted.TryAdd(name, [.. loads.Where(load => load.Circuit == name)]))
        {
            return default;
        }

        var demand = counted[name].Aggregate(default(CircuitDemand), (sum, load) => sum.Add(load.MaximumPower, load.Phases));
        foreach (var (child, circuit) in circuits.Where(circuit => circuit.Value?.Parent == name))
        {
            var taken = GetDemand(circuits, child, loads, counted, voltage);
            taken = circuit.IsEnforcedByDevices ? Limit(circuit, taken, voltage) : taken;
            demand = new CircuitDemand(demand.Power + taken.Power, demand.ThreePhasePower + taken.ThreePhasePower);
        }

        return demand;
    }

    private static CircuitDemand Limit(CircuitConfiguration circuit, CircuitDemand demand, decimal voltage)
    {
        var maximumThreePhasePower = circuit.MaximumCurrent * voltage * 3 ?? decimal.MaxValue;
        return new CircuitDemand(
            Math.Min(demand.Power, Math.Min(circuit.MaximumPower ?? decimal.MaxValue, maximumThreePhasePower)),
            Math.Min(demand.ThreePhasePower, maximumThreePhasePower));
    }
}
