using HomeBlaze.Energy.Allocation.Inputs;

namespace HomeBlaze.Energy.Simulation.Execution;

/// <summary>
/// What is known about a load at the start of a step. It contains nothing about the future, such as how much energy the car still wants.
/// </summary>
/// <param name="Load">The load, with the number of phases that is known for the car.</param>
/// <param name="IsPluggedIn">Whether a car is plugged in, also when it is full.</param>
/// <param name="Power">Power in W that the load drew in the step before.</param>
/// <param name="State">The state of the last decision, empty for a car that was just plugged in.</param>
/// <param name="Level">The estimated charge level of the car from 0 to 1, or null when it is not known.</param>
/// <param name="RequestsFastPower">Whether the car needs full power now, because it is below its minimum level.</param>
internal readonly record struct LoadObservation(
    SimulatedLoad Load, bool IsPluggedIn, decimal Power, LoadState State, decimal? Level = null, bool RequestsFastPower = false);
