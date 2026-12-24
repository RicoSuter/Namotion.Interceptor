namespace HomeBlaze.Energy.Blazor.Reliability;

/// <summary>How close the simulation is to the meters.</summary>
internal enum ReliabilityLevel
{
    /// <summary>It is not known yet, because a car is still plugged in or there is nearly no energy.</summary>
    Unknown,

    /// <summary>The numbers can be trusted.</summary>
    Good,

    /// <summary>The numbers show the direction.</summary>
    Fair,

    /// <summary>The numbers say little.</summary>
    Poor
}
