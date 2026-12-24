namespace HomeBlaze.Energy.Results;

/// <summary>
/// Which car was plugged in during a session, and the charge level it came with.
/// </summary>
/// <param name="Name">The name of the car in the configuration of the load, or null when it is not clear which of several cars it was.</param>
/// <param name="LevelAtPlugIn">
/// The level from 0 to 1 at the plug in, or null when it is not known: the car has reported none since the last unplugging, or the recorded energy does not
/// fit to it. It can come from a reading after the plug in, so the manager may have known it only later.
/// </param>
/// <param name="MinimumLevel">The level from 0 to 1 up to which the car charges at once, or null without a name.</param>
public sealed record SessionVehicle(string? Name, decimal? LevelAtPlugIn, decimal? MinimumLevel)
{
    /// <summary>
    /// Whether the real car has a known level that is clearly below the one at which it stops charging by itself. When it does not charge, it is not full.
    /// </summary>
    public bool IsReallyBelowLimit { get; init; }
}
