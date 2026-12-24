using System.Collections.Immutable;
using HomeBlaze.Energy.Simulation.House;
using HomeBlaze.Samples.Charging;

namespace HomeBlaze.Samples.Simulation;

/// <summary>
/// The properties of a simulated house.
/// </summary>
/// <param name="PeakPower">The peak power of the PV in W.</param>
/// <param name="Battery">The battery, or null for a house without one.</param>
/// <param name="Weather">The sun of its days.</param>
/// <param name="Household">What it needs without its cars.</param>
/// <param name="SharedCableCurrent">The most the common cable of the chargers carries per phase in A, or null when they share none.</param>
/// <param name="Chargers">The chargers.</param>
internal sealed record HouseOptions(
    decimal PeakPower,
    BatteryOptions? Battery,
    WeatherPlan Weather,
    HouseholdPlan Household,
    decimal? SharedCableCurrent,
    ImmutableArray<ChargerOptions> Chargers);
