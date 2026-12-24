namespace HomeBlaze.Energy.Surplus;

/// <summary>
/// The result of a surplus calculation.
/// </summary>
/// <param name="Surplus">Power in W that is available to loads. Negative when loads have to reduce.</param>
/// <param name="BatteryRule">The battery rule that applied.</param>
internal sealed record SurplusResult(decimal Surplus, BatteryRule BatteryRule);
