namespace HomeBlaze.Energy.Simulation.Recording.Sources;

/// <summary>
/// Where the history has what an energy manager has done with a load. Each path is null when it is not used.
/// </summary>
/// <param name="ModePath">Path of the mode of the load.</param>
/// <param name="RequestedPowerPath">Path of the power in W that the manager asked of the load, null while the load ran by itself.</param>
/// <param name="ReasonPath">Path of the reason for this power.</param>
/// <param name="StatePath">Path of what the manager did with the load, which says whether it ran by itself.</param>
internal sealed record RecordedLoadControl(string? ModePath, string? RequestedPowerPath, string? ReasonPath, string? StatePath);
