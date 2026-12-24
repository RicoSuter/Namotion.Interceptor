namespace HomeBlaze.Energy.Loads.Setpoints;

/// <summary>
/// How a flexible load takes part in the allocation of surplus power.
/// </summary>
public enum FlexibleLoadMode
{
    /// <summary>The load is not powered.</summary>
    Off,

    /// <summary>The load runs by itself, without being steered.</summary>
    Normal,

    /// <summary>
    /// The load runs when there is enough surplus power for it. Depending on its settings and the site, it can also draw from the grid or the
    /// house battery: within an allowance, at its minimum power while surplus is missing, or at its maximum when it needs power at once.
    /// </summary>
    Optimize,

    /// <summary>The load is powered at its maximum, whatever the surplus.</summary>
    Fast
}
