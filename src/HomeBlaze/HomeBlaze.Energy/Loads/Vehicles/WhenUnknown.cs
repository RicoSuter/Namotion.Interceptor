namespace HomeBlaze.Energy.Loads.Vehicles;

/// <summary>
/// How a car charges while its charge level is unknown.
/// </summary>
public enum WhenUnknown
{
    /// <summary>The car only charges from the surplus.</summary>
    SurplusOnly,

    /// <summary>The car charges at once at full power, as if it was below its minimum level.</summary>
    Fast
}
