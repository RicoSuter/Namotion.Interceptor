namespace HomeBlaze.Energy.Loads;

/// <summary>
/// What a load in mode Optimize does while the surplus or its own power is not known, for example because a meter is offline.
/// </summary>
public enum WhenDataMissing
{
    /// <summary>The load runs by itself, as without the energy manager.</summary>
    Normal,

    /// <summary>The load runs at its minimum power. Not possible for a load that can only be switched on and off.</summary>
    Minimum,

    /// <summary>The load is off.</summary>
    Off
}
