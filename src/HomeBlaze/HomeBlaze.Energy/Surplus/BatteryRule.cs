namespace HomeBlaze.Energy.Surplus;

/// <summary>
/// How the house battery constrains the loads.
/// </summary>
internal enum BatteryRule
{
    /// <summary>The site has no battery.</summary>
    NoBattery,

    /// <summary>The battery is below the priority level and charges before loads get surplus.</summary>
    ChargesFirst,

    /// <summary>The battery is at or above the priority level and its charging power is available to loads.</summary>
    SharesWithLoads,

    /// <summary>The battery level reaches the buffer level, so running loads may keep running from it.</summary>
    KeepsLoadsRunning,

    /// <summary>The battery level reaches the buffer start level, so loads may start from it.</summary>
    StartsLoads
}
