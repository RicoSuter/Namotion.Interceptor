using HomeBlaze.Energy.Allocation.Inputs;

namespace HomeBlaze.Energy.Tests.Testing;

/// <summary>
/// A load of a <see cref="PlantSimulation"/>.
/// </summary>
/// <param name="Input">The load at the start.</param>
/// <param name="GetDraw">The power in W the load draws at a setpoint in W above 0, at the time since the start.</param>
internal sealed record PlantLoad(LoadInput Input, Func<decimal, TimeSpan, decimal> GetDraw);
