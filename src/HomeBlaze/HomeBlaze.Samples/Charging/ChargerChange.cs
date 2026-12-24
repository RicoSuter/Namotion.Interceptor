namespace HomeBlaze.Samples.Charging;

/// <summary>
/// Changes the state of a charger, or throws when it does not allow the change.
/// </summary>
/// <param name="options">The properties of the charger.</param>
/// <param name="state">The present state of the charger.</param>
/// <param name="time">The time in the house.</param>
internal delegate ChargerState ChargerChange(ChargerOptions options, ChargerState state, DateTimeOffset time);
