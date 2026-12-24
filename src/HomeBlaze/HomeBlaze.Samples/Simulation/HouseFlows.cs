using System.Collections.Immutable;

namespace HomeBlaze.Samples.Simulation;

/// <summary>
/// The powers in a simulated house in whole W. They balance: <c>GridPower = HouseholdPower + ChargingPowers - PvPower - BatteryPower</c>.
/// </summary>
/// <param name="PvPower">What the PV produces.</param>
/// <param name="HouseholdPower">What the house needs without its cars.</param>
/// <param name="BatteryPower">What the battery supplies, below 0 while it charges.</param>
/// <param name="GridPower">What comes from the grid, below 0 for what goes into it.</param>
/// <param name="ChargingPowers">What the cars draw, by the name of their charger.</param>
internal sealed record HouseFlows(
    decimal PvPower, decimal HouseholdPower, decimal BatteryPower, decimal GridPower, ImmutableDictionary<string, decimal> ChargingPowers);
