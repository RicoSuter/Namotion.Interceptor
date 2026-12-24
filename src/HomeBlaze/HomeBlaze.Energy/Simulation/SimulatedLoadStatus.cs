using HomeBlaze.Energy.Allocation.Decisions;

namespace HomeBlaze.Energy.Simulation;

/// <summary>
/// What a load would do with a manager.
/// </summary>
/// <param name="LoadId">The identifier of the charger.</param>
/// <param name="Power">Power in W that the load draws in the simulation.</param>
/// <param name="Reason">Why the manager gave the load its setpoint.</param>
internal sealed record SimulatedLoadStatus(string LoadId, decimal Power, LoadReason Reason);
