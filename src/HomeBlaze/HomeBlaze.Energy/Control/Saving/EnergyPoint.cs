namespace HomeBlaze.Energy.Control.Saving;

/// <summary>
/// The energy that a charger had delivered at a time.
/// </summary>
/// <param name="Time">The time.</param>
/// <param name="Energy">The energy in Wh since any earlier time, the same one for all points of a charger.</param>
internal sealed record EnergyPoint(DateTimeOffset Time, decimal Energy);
