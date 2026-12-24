using System.Collections.Immutable;
using HomeBlaze.Energy.Simulation.House;
using HomeBlaze.Samples.Charging;

namespace HomeBlaze.Samples.Simulation;

/// <summary>
/// The state of a simulated house at a time. Energies are in Wh.
/// </summary>
/// <param name="Time">The time in the house.</param>
/// <param name="House">The battery.</param>
/// <param name="Chargers">The chargers by name.</param>
internal sealed record HouseState(DateTimeOffset Time, VirtualHouse House, ImmutableDictionary<string, ChargerState> Chargers)
{
    /// <summary>The energy from the grid.</summary>
    public decimal ImportedEnergy { get; init; }

    /// <summary>The energy into the grid.</summary>
    public decimal ExportedEnergy { get; init; }

    /// <summary>The energy of the PV.</summary>
    public decimal ProducedEnergy { get; init; }

    /// <summary>The energy of the house without its cars.</summary>
    public decimal HouseholdEnergy { get; init; }

    /// <summary>
    /// Sets all counters to 0. History takes a counter that falls for one that began again at 0, and counts its whole new value as energy.
    /// </summary>
    public HouseState WithoutEnergy() => this with
    {
        ImportedEnergy = 0m,
        ExportedEnergy = 0m,
        ProducedEnergy = 0m,
        HouseholdEnergy = 0m,
        Chargers = Chargers.ToImmutableDictionary(charger => charger.Key, charger => charger.Value with { ChargedEnergy = 0m })
    };
}
