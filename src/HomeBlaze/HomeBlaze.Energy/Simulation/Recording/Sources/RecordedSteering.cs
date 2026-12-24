namespace HomeBlaze.Energy.Simulation.Recording.Sources;

/// <summary>
/// Where the history has what another energy manager has done with a charger.
/// </summary>
/// <param name="LoadId">The <see cref="RecordedCharger.Id"/> of the charger.</param>
/// <param name="IsControllingPath">Path that says whether the other manager controlled its loads.</param>
/// <param name="RequestedPowerPath">Path of the power in W that it asked of the charger, null while the charger ran by itself.</param>
/// <param name="ReasonPath">Path of the reason for this power.</param>
/// <param name="StatePath">Path of what it did with the charger, which says whether the charger ran by itself.</param>
internal sealed record RecordedSteering(
    string LoadId, string IsControllingPath, string? RequestedPowerPath, string? ReasonPath, string? StatePath);
