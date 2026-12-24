using HomeBlaze.Energy.Blazor.Sessions;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Results.Profiles;

namespace HomeBlaze.Energy.Blazor.Days;

/// <summary>Finds the day that the page shows.</summary>
internal static class DayChoice
{
    /// <summary>
    /// Finds the index of a day in the results. Without one, or for a day that is not there, it is the last one on which a car charged and all cars
    /// have finished, really and with the energy manager, because only then both can be compared. Without such a day it is the last one.
    /// </summary>
    /// <param name="results">The results with at least one day.</param>
    /// <param name="day">The chosen day, or null.</param>
    public static int Find(SimulationComparison results, DateOnly? day)
    {
        var profiles = results.DayProfiles;
        for (var index = profiles.Length - 1; index >= 0; index--)
        {
            if (profiles[index].Date == day)
            {
                return index;
            }
        }

        for (var index = profiles.Length - 1; index >= 0; index--)
        {
            if (HasCharging(profiles[index]) && IsFinished(results, index))
            {
                return index;
            }
        }

        return profiles.Length - 1;
    }

    private static bool HasCharging(DayProfile profile) =>
        profile.Real.Loads.Concat(profile.WithManager.Loads).Any(load => load.Periods.Any(period => period.IsCharging));

    private static bool IsFinished(SimulationComparison results, int index)
    {
        var from = results.DayProfiles[index].Start;
        var to = index < results.DayProfiles.Length - 1 ? results.DayProfiles[index + 1].Start : results.To;
        return results.Sessions
            .Where(session => session.PluggedInAt < to && !(session.UnpluggedAt <= from))
            .All(session => session.UnpluggedAt is not null || IsFull(session, results.To));
    }

    private static bool IsFull(SessionResult session, DateTimeOffset now) =>
        FullCar.GetReallyFullSince(session, now) is not null && FullCar.GetFullSince(session, session.WithManager) is not null;
}
