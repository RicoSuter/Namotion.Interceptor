using HomeBlaze.Energy.Results;

namespace HomeBlaze.Energy.Blazor.Sessions;

/// <summary>Finds out when a car has all its energy, so that it neither waits for the sun nor stops because of it.</summary>
internal static class FullCar
{
    /// <summary>
    /// Gets when the car of a session was full, its plug in when it needed nearly no energy at all, or null when it was not full until the end of
    /// the session or the simulated time, or only then.
    /// </summary>
    /// <param name="session">The session.</param>
    /// <param name="charging">Its charging in the simulation.</param>
    public static DateTimeOffset? GetFullSince(SessionResult session, SessionCharging charging) => charging switch
    {
        { MissingEnergy: >= SessionSummary.MinimumMissingEnergy } => null,
        { StartedAt: null, Energy.Total: < SessionSummary.MinimumMissingEnergy } => session.PluggedInAt,
        _ => charging.EndedAt
    };

    /// <summary>
    /// Gets since when a car is really full, or null when it is not. Nothing measures this, so one that is still plugged in is full when it has
    /// charged and then stopped for a while, and one that has left got what it wanted, also when this was nothing. A known level that is clearly below the
    /// charge limit says that it is not full.
    /// </summary>
    /// <param name="session">The session.</param>
    /// <param name="until">The end of the simulated time.</param>
    public static DateTimeOffset? GetReallyFullSince(SessionResult session, DateTimeOffset until)
    {
        if (session.Vehicle is { IsReallyBelowLimit: true })
        {
            return null;
        }

        if (session.UnpluggedAt is null)
        {
            return until - session.Real.EndedAt >= SessionResult.MinimumPauseOfFullCar ? session.Real.EndedAt : null;
        }

        return session.Real.StartedAt is null ? session.PluggedInAt : session.Real.EndedAt;
    }
}
