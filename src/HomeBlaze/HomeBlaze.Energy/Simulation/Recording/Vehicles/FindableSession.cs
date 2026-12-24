namespace HomeBlaze.Energy.Simulation.Recording.Vehicles;

/// <summary>
/// A session with what is needed to find out which report of a car belongs to it.
/// </summary>
/// <param name="Session">The session.</param>
/// <param name="ReportingDelay">The reporting delay of its charger.</param>
/// <param name="WasPluggedInBefore">Whether the car was already plugged in before the recorded time, so that nobody knows since when.</param>
internal sealed record FindableSession(ChargingSession Session, TimeSpan ReportingDelay, bool WasPluggedInBefore)
{
    // For a car that is asked every 5 min.
    private static readonly TimeSpan MaximumReportInterval = TimeSpan.FromMinutes(6);

    /// <summary>
    /// How long before the charger a car can report the plug in. At most the time that ends a session, because what comes later can be in another read.
    /// </summary>
    public TimeSpan Tolerance => ReportingDelay < SessionReader.MinimumUnpluggedTime ? ReportingDelay : SessionReader.MinimumUnpluggedTime;

    /// <summary>
    /// Whether a car was plugged in at a time, also when the charger only reported it a moment later.
    /// </summary>
    public bool IsOpen(DateTimeOffset time) => time >= Session.PluggedInAt - Tolerance && !(time >= Session.UnpluggedAt);

    /// <summary>
    /// Whether a car that reports regularly has its first report since the plug in at a time.
    /// </summary>
    public bool HasJustBegun(DateTimeOffset time) => IsOpen(time) && time <= Session.PluggedInAt + MaximumReportInterval;
}
