using HomeBlaze.Energy.Results;

namespace HomeBlaze.Energy.Blazor.Sessions;

/// <summary>
/// The two charges that a session compares. While the energy manager really controls a car, what really happened is the charge with it.
/// </summary>
/// <param name="WithoutManager">The charge without the energy manager.</param>
/// <param name="WithManager">The charge with it.</param>
/// <param name="IsControlled">Whether the second one is real and the first one simulated. Otherwise it is the other way round.</param>
internal sealed record SessionSides(SessionCharging WithoutManager, SessionCharging WithManager, bool IsControlled)
{
    private const decimal LargerPart = 0.5m;

    /// <summary>Chooses the two charges of a session. When the energy manager was switched on or off meanwhile, the larger part of the time decides.</summary>
    public static SessionSides Create(SessionResult session) => session.ActiveShare > LargerPart
        ? new SessionSides(session.WithoutManager, session.Real, IsControlled: true)
        : new SessionSides(session.Real, session.WithManager, IsControlled: false);
}
