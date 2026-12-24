using HomeBlaze.Energy.Results;

namespace HomeBlaze.Energy.Blazor.Sessions;

/// <summary>
/// What the energy manager would change for the cars in the whole time.
/// </summary>
/// <param name="ChargedCount">
/// How often a car charged and left. One that was already plugged in at the start of the simulation does not count, because a part of its charging is
/// unknown, and one that the energy manager really controlled does not either, because it lacks nothing compared with what it really got.
/// </param>
/// <param name="MissingCount">How often one of these cars would have left with noticeably less energy.</param>
/// <param name="MissingEnergy">The energy in Wh that these cars would have had less, all together.</param>
/// <param name="SunShareWithoutManager">The share from 0 to 1 of the energy of the cars that comes from the sun without the energy manager, null without energy.</param>
/// <param name="SunShareWithManager">The same share with the energy manager.</param>
internal sealed record SessionSummary(int ChargedCount, int MissingCount, decimal MissingEnergy, decimal? SunShareWithoutManager, decimal? SunShareWithManager)
{
    /// <summary>The energy in Wh from which less energy in a car is worth a warning. It is the smallest one that is shown.</summary>
    public const decimal MinimumMissingEnergy = 100m;

    /// <summary>Creates the summary of the results.</summary>
    public static SessionSummary Create(SimulationComparison results)
    {
        var charged = results.Sessions.Where(session => IsCounted(session, results)).ToArray();
        var less = charged.Where(session => IsLess(session, results)).ToArray();
        return new SessionSummary(
            charged.Length,
            less.Length,
            less.Sum(session => session.WithManager.MissingEnergy),
            GetSunShare(results.ActivePeriods.IsEmpty ? results.Real : results.WithoutManager),
            GetSunShare(results.WithManager));
    }

    /// <summary>Whether a car left with noticeably less energy with the energy manager, and its charge counts.</summary>
    public static bool IsLess(SessionResult session, SimulationComparison results) =>
        IsCounted(session, results) && session.WithManager.MissingEnergy >= MinimumMissingEnergy;

    /// <summary>Whether the car was already plugged in when the simulated time begins, so that nobody knows what it did before.</summary>
    public static bool WasThereAtStart(SessionResult session, SimulationComparison results) => session.PluggedInAt <= results.From;

    private static bool IsCounted(SessionResult session, SimulationComparison results) =>
        session is { IsPreliminary: false, Real.StartedAt: not null }
        && !WasThereAtStart(session, results)
        && !SessionSides.Create(session).IsControlled;

    private static decimal? GetSunShare(EnergyTotals totals)
    {
        var energy = totals.Loads.Sum(load => load.Energy.Total);
        return energy > 0m ? totals.Loads.Sum(load => load.Energy.FromPv) / energy : null;
    }
}
