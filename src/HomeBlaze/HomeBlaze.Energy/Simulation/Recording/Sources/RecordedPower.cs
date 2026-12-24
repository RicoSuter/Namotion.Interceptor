namespace HomeBlaze.Energy.Simulation.Recording.Sources;

/// <summary>
/// A recorded power in W.
/// </summary>
/// <param name="Path">Path of the recorded property in the history.</param>
/// <param name="IsInverted">True when the recorded sign is the opposite of the expected one.</param>
internal sealed record RecordedPower(string Path, bool IsInverted);
