namespace HomeBlaze.Energy.Control.Circuits;

/// <summary>
/// What a load can take from its circuits before and after a decision.
/// </summary>
/// <param name="Circuit">The name of the circuit of the load, or null.</param>
/// <param name="Phases">The number of phases of the load.</param>
/// <param name="PossiblePower">The most in W that the load can draw now, until its device has shown a lower setpoint.</param>
internal readonly record struct CircuitLoad(string? Circuit, int Phases, decimal PossiblePower);
