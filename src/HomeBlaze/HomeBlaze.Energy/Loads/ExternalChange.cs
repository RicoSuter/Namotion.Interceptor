namespace HomeBlaze.Energy.Loads;

/// <summary>
/// What happens after somebody else has switched off a load, for example paused a charger in its app.
/// </summary>
/// <remarks>
/// That somebody else has switched on a load again that the energy manager holds off cannot be noticed. The manager switches it off again.
/// </remarks>
public enum ExternalChange
{
    /// <summary>The energy manager leaves the load alone until it is not ready anymore, for a charger until the car is unplugged, or until its mode changes.</summary>
    RespectUntilNotReady,

    /// <summary>The energy manager leaves the load alone until its mode changes.</summary>
    RespectUntilModeChanged,

    /// <summary>The energy manager switches the load on again when it is time for it.</summary>
    Override
}
