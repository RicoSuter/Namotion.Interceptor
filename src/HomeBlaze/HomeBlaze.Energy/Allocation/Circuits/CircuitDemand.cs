namespace HomeBlaze.Energy.Allocation.Circuits;

/// <summary>
/// The power of some loads, as a circuit counts it.
/// </summary>
/// <param name="Power">The sum in W, for a limit of the power.</param>
/// <param name="ThreePhasePower">
/// The current of one phase as the power in W of a three-phase load that draws it, for a limit of the current. In A, the power of a three-phase
/// load would often be no finite decimal, so a maximum that fits exactly would seem to exceed the limit.
/// </param>
internal readonly record struct CircuitDemand(decimal Power, decimal ThreePhasePower)
{
    /// <summary>Adds a load, with all loads on the same phases. So a one-phase load counts three times for the current.</summary>
    public CircuitDemand Add(decimal power, int phases) => new(Power + power, ThreePhasePower + power * (3 / phases));
}
