namespace HomeBlaze.Energy.Control.Circuits;

/// <summary>
/// A load whose device runs by itself.
/// </summary>
/// <param name="Circuit">The name of its circuit.</param>
/// <param name="IsCharger">Whether it is a wallbox.</param>
/// <param name="Phases">The number of phases of the load.</param>
/// <param name="MaximumPower">The most in W that it can draw with the limit of its owner.</param>
internal sealed record UncontrolledLoad(string Circuit, bool IsCharger, int Phases, decimal MaximumPower);
