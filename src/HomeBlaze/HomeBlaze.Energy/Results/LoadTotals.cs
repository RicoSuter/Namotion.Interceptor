using HomeBlaze.Energy.Simulation.House;

namespace HomeBlaze.Energy.Results;

/// <summary>
/// What a load got in a period.
/// </summary>
/// <param name="LoadId">The identifier of the charger.</param>
/// <param name="Energy">The energy by source.</param>
/// <param name="MissingEnergy">
/// Energy in Wh that cars wanted but did not get in the simulation. It counts on the last day on which the car was plugged in. While a car is
/// still plugged in at the end, this is what it lacks so far. Always 0 for the recorded values.
/// </param>
public sealed record LoadTotals(string LoadId, EnergySplit Energy, decimal MissingEnergy);
