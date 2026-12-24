using System.Collections.Immutable;
using HomeBlaze.Energy.Loads.Vehicles;

namespace HomeBlaze.Energy.Simulation.Vehicles;

/// <summary>
/// The cars that can be plugged in at a charger.
/// </summary>
/// <param name="Vehicles">The cars, at least one.</param>
/// <param name="WhenUnknown">How a car charges while its level is not known.</param>
internal sealed record SimulatedVehicles(ImmutableArray<SimulatedVehicle> Vehicles, WhenUnknown WhenUnknown)
{
    // A record compares an array by its reference, and every update creates a new one to find out whether a setting has changed.
    public bool Equals(SimulatedVehicles? other) =>
        other is not null && WhenUnknown == other.WhenUnknown && Vehicles.SequenceEqual(other.Vehicles);

    public override int GetHashCode() => HashCode.Combine(WhenUnknown, Vehicles.Length);
}
