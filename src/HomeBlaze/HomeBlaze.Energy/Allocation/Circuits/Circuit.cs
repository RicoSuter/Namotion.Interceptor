using HomeBlaze.Energy.Allocation.Inputs;

namespace HomeBlaze.Energy.Allocation.Circuits;

/// <summary>
/// A circuit with the power that is taken from it so far in one allocation.
/// </summary>
internal sealed class Circuit
{
    private readonly decimal? _maximumPower;
    private readonly decimal? _maximumThreePhasePower;
    private CircuitDemand _taken;

    public Circuit(CircuitInput input)
    {
        IsEnforcedByDevices = input.IsEnforcedByDevices;
        _maximumPower = input.MaximumPower;
        _maximumThreePhasePower = input.MaximumCurrent * input.PhaseVoltage * 3;
    }

    /// <summary>The circuit that supplies this one, or null.</summary>
    public Circuit? Parent { get; set; }

    public bool IsEnforcedByDevices { get; }

    /// <summary>Takes the power in W from the circuit, or gives it back when it is below 0.</summary>
    public void Take(decimal power, int phases) => _taken = _taken.Add(power, phases);

    /// <summary>Whether the circuit has room for the power in W on top of what is taken.</summary>
    public bool CanTake(decimal power, int phases)
    {
        var demand = _taken.Add(power, phases);
        return IsWithin(demand.Power, _maximumPower) && IsWithin(demand.ThreePhasePower, _maximumThreePhasePower);
    }

    /// <summary>The power in W that each of some loads can take from the circuit at the same time, below 0 when more than the limit is taken.</summary>
    /// <param name="loads">The loads with 1 W each.</param>
    /// <param name="reserved">What others are about to take.</param>
    public decimal GetEvenShare(CircuitDemand loads, CircuitDemand reserved) => Math.Min(
        (_maximumPower - _taken.Power - reserved.Power) / loads.Power ?? decimal.MaxValue,
        (_maximumThreePhasePower - _taken.ThreePhasePower - reserved.ThreePhasePower) / loads.ThreePhasePower ?? decimal.MaxValue);

    // Powers that are no finite decimal leave a tiny rounding error in the sums, which must not decide whether a load fits.
    private static bool IsWithin(decimal power, decimal? maximum) => maximum is not { } limit || Math.Round(power - limit, 6) <= 0;
}
