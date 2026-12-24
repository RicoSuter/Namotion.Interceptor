using HomeBlaze.Energy.Blazor.Sessions;
using HomeBlaze.Energy.Results;

namespace HomeBlaze.Energy.Blazor.Decisions;

/// <summary>What the car at a wallbox really does at the end of the simulated time.</summary>
/// <param name="Headline">What it does.</param>
/// <param name="SinceLabel">What began at <paramref name="Since"/>.</param>
/// <param name="Since">Since when.</param>
internal sealed record RealState(string Headline, string SinceLabel, DateTimeOffset Since)
{
    /// <summary>Gets the state, or null when no car is plugged in.</summary>
    /// <param name="results">The results with the sessions.</param>
    /// <param name="loadId">The wallbox.</param>
    public static RealState? Create(SimulationComparison results, string loadId)
    {
        if (results.Sessions.LastOrDefault(session => session.LoadId == loadId) is not { UnpluggedAt: null } session)
        {
            return null;
        }

        if (FullCar.GetReallyFullSince(session, results.To) is { } fullSince)
        {
            return new RealState("Probably full", "since", fullSince);
        }

        // What began with the simulated time can have begun earlier.
        var wasThereAtStart = SessionSummary.WasThereAtStart(session, results);
        return session.Real switch
        {
            { EndedAt: { } stopped } => new RealState("Not charging", "since", stopped),
            { StartedAt: { } started } => new RealState("Charging", wasThereAtStart && started <= session.PluggedInAt ? "since before" : "since", started),
            _ => new RealState("Not charging", wasThereAtStart ? "plugged in since before" : "plugged in since", session.PluggedInAt)
        };
    }
}
