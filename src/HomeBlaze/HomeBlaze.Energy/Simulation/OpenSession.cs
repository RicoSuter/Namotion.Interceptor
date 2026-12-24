using HomeBlaze.Energy.Simulation.Recording;

namespace HomeBlaze.Energy.Simulation;

/// <summary>
/// The session of a car that is still plugged in at the end of the simulated time.
/// </summary>
/// <param name="Load">The load of the charger.</param>
/// <param name="Session">The session.</param>
/// <param name="UnpluggedAt">When the car before was unplugged, or the start of the simulation when that is not known.</param>
internal sealed record OpenSession(SimulatedLoad Load, ChargingSession Session, DateTimeOffset UnpluggedAt);
