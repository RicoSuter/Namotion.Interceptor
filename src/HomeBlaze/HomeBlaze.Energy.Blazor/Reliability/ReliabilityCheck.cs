using System.Collections.Immutable;
using HomeBlaze.Energy.Results;

namespace HomeBlaze.Energy.Blazor.Reliability;

/// <summary>
/// The answer to the question how reliable the results are.
/// </summary>
/// <param name="Level">How close the simulation is to reality.</param>
/// <param name="Real">What was really bought, sold and paid on the days that are compared.</param>
/// <param name="Simulated">The same in the simulation, with the energy manager only while it was really active.</param>
/// <param name="LeavesOutDays">
/// Whether days are not compared, because a car that arrived on them or before is still plugged in. What the simulation assumes for it has not
/// happened yet.
/// </param>
/// <param name="Deviation">
/// The energy that this simulation bought and sold differently than the real house, as a share of all energy that was really
/// bought and sold. Unlike a deviation of the cost, it stays small for a good simulation of a house whose cost is close to 0. Null when unknown.
/// </param>
/// <param name="CoveredShare">The share from 0 to 1 of the time since the first recorded values for which all values were recorded.</param>
/// <param name="Hints">What the owner should check, because the recorded values contradict each other.</param>
internal sealed record ReliabilityCheck(
    ReliabilityLevel Level,
    GridTotals Real,
    GridTotals Simulated,
    bool LeavesOutDays,
    decimal? Deviation,
    decimal CoveredShare,
    ImmutableArray<string> Hints)
{
    private const decimal MaximumGoodDeviation = 0.10m;
    private const decimal MaximumFairDeviation = 0.20m;
    private const decimal MaximumNegativeConsumption = 0.10m;
    private const decimal MaximumNegativePvEnergy = 0.20m;
    private const decimal MinimumDaysForPv = 7m;
    private const decimal MinimumEnergy = 1000m;

    /// <summary>Whether an energy manager really controlled cars on any of the compared days. The compared cars then charge as the real ones.</summary>
    public bool HasControlledDays { get; private init; }

    /// <summary>Whether none did on any of them. The compared cars then charge at once.</summary>
    public bool HasOtherDays { get; private init; }

    /// <summary>Whether the results are so far from reality, or so contradictory, that the saving says nothing.</summary>
    public bool IsDoubtful => Level == ReliabilityLevel.Poor || !Hints.IsEmpty;

    /// <summary>Checks the results.</summary>
    /// <param name="results">The results.</param>
    /// <param name="hasBattery">Whether the house has a battery that can be the cause of a problem.</param>
    public static ReliabilityCheck Create(SimulationComparison results, bool hasBattery)
    {
        var days = results.Days.Where(day => !day.IsPreliminary).ToArray();
        var (real, simulated) = (GridTotals.Create(days.Select(day => day.Real)), GridTotals.Create(days.Select(day => day.Reference)));
        var deviation = GetDeviation(real, simulated);

        // The shown whole percent decide, so that the same number never has two verdicts.
        var level = (deviation is { } value ? decimal.Round(value, 2, MidpointRounding.AwayFromZero) : (decimal?)null) switch
        {
            null => ReliabilityLevel.Unknown,
            <= MaximumGoodDeviation => ReliabilityLevel.Good,
            <= MaximumFairDeviation => ReliabilityLevel.Fair,
            _ => ReliabilityLevel.Poor
        };

        return new ReliabilityCheck(
            level, real, simulated, days.Length < results.Days.Length, deviation, GetCoveredShare(results), [.. GetHints(results, hasBattery)])
        {
            HasControlledDays = days.Any(IsControlled), HasOtherDays = days.Any(day => !IsControlled(day))
        };
    }

    private static bool IsControlled(DayResult day) => day.ActiveShare > 0m || day.OtherActiveShare > 0m;

    private static decimal? GetDeviation(GridTotals real, GridTotals simulated)
    {
        var energy = real.ImportedEnergy + real.ExportedEnergy;
        return energy >= MinimumEnergy
            ? (Math.Abs(simulated.ImportedEnergy - real.ImportedEnergy) + Math.Abs(simulated.ExportedEnergy - real.ExportedEnergy)) / energy
            : null;
    }

    private static decimal GetCoveredShare(SimulationComparison results)
    {
        var time = results.To - (results.CoveredFrom ?? results.From);
        return time > TimeSpan.Zero
            ? Math.Min(1m, results.CoveredShare * (results.To - results.From).Ticks / time.Ticks)
            : results.CoveredShare;
    }

    private static IEnumerable<string> GetHints(SimulationComparison results, bool hasBattery)
    {
        if (results.NegativeConsumption > MaximumNegativeConsumption)
        {
            yield return "The meters do not add up: at times the house would use less than nothing. Check whether a meter is missing, "
                + "and whether every meter counts in the right direction. If one does not, turn its direction around.";
        }

        // A few sunless days let it look like a wrong sign, also when everything is right.
        var coveredDays = results.CoveredShare * (decimal)(results.To - results.From).TotalDays;
        if (results.NegativePvEnergy > MaximumNegativePvEnergy && coveredDays >= MinimumDaysForPv)
        {
            yield return "The solar power does not add up: at times it would be less than nothing. Check whether "
                + $"{(hasBattery ? "the solar power and the battery count" : "the solar power counts")} in the right direction. If not, turn the direction around.";
        }
    }
}
