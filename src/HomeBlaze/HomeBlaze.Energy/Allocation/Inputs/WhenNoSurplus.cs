namespace HomeBlaze.Energy.Allocation.Inputs;

/// <summary>
/// What a load in mode Optimize does while nothing covers its minimum power.
/// </summary>
public enum WhenNoSurplus
{
    /// <summary>The load goes off after its stop delay and its minimum on time.</summary>
    Off,

    /// <summary>The load stays at its minimum power, and starts at it without waiting for surplus.</summary>
    Minimum
}
