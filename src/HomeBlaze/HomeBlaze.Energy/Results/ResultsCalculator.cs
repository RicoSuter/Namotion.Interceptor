using System.Collections.Immutable;
using HomeBlaze.Energy.Results.Accumulation;
using HomeBlaze.Energy.Results.Profiles;
using HomeBlaze.Energy.Simulation;
using HomeBlaze.Energy.Simulation.House;

namespace HomeBlaze.Energy.Results;

/// <summary>
/// Calculates the results of a simulation from the sums of its days and sessions.
/// </summary>
internal static class ResultsCalculator
{
    /// <param name="options">The options of the simulation.</param>
    /// <param name="from">Start of the simulated time.</param>
    /// <param name="to">End of the simulated time.</param>
    /// <param name="days">The days in their order.</param>
    /// <param name="sessions">The sessions in their order.</param>
    /// <param name="dayProfiles">The course of the last days.</param>
    public static SimulationComparison Calculate(
        SimulationOptions options,
        DateTimeOffset from,
        DateTimeOffset to,
        IReadOnlyCollection<DayAccumulator> days,
        IReadOnlyCollection<SessionAccumulator> sessions,
        ImmutableArray<DayProfile> dayProfiles)
    {
        var coveredTime = SumTime(days, day => day.CoveredTime);
        var averageImportPrice = coveredTime > TimeSpan.Zero
            ? days.Sum(day => day.ImportPriceHours) * TimeSpan.TicksPerHour / coveredTime.Ticks
            : 0m;

        // Everything from the first plug in of an open session on is calculated again when the session ends.
        DateOnly? preliminaryFrom = sessions.FirstOrDefault(session => session.Session.UnpluggedAt is null) is { } open
            ? options.GetLocalDate(open.Session.PluggedInAt)
            : null;

        ImmutableArray<string> loadIds = [.. options.Loads.Select(load => load.Charger.Id)];
        ImmutableArray<DayResult> dayResults = [.. days.Select(day => CreateDay(day, loadIds, isPreliminary: day.Date >= preliminaryFrom))];
        var real = SumTotals(dayResults, loadIds, day => day.Real);
        var withoutManager = SumTotals(dayResults, loadIds, day => day.WithoutManager);
        var withManager = SumTotals(dayResults, loadIds, day => day.WithManager);

        return new SimulationComparison(
            from,
            to,
            GetShare(coveredTime, SumTime(days, day => day.Time)),
            days.Select(day => day.CoveredFrom).FirstOrDefault(time => time is not null),
            averageImportPrice,
            real,
            withoutManager,
            withManager,
            GetNegativeShare(days.Sum(day => day.NegativeConsumption), days.Sum(day => day.ConsumedEnergy)),
            GetNegativeShare(days.Sum(day => day.NegativePvEnergy), real.PvEnergy),
            dayResults,
            [.. sessions.Select(session => session.CreateResult(averageImportPrice, to))],
            dayProfiles);
    }

    private static DayResult CreateDay(DayAccumulator day, ImmutableArray<string> loadIds, bool isPreliminary)
    {
        var withoutManager = day[SimulationVariant.WithoutManager].CreateTotals(loadIds);
        return new DayResult(
            day.Date,
            GetShare(day.CoveredTime, day.Time),
            isPreliminary,
            day[SimulationVariant.Real].CreateTotals(loadIds),
            withoutManager,
            day[SimulationVariant.WithManager].CreateTotals(loadIds))
        {
            ActiveShare = day.ManagerTime.ActiveShare,
            OtherActiveShare = day.ManagerTime.OtherActiveShare,
            Reference = day.ManagerTime.HasManager ? day.Replay.CreateTotals([]) : withoutManager
        };
    }

    private static EnergyTotals SumTotals(ImmutableArray<DayResult> days, ImmutableArray<string> loadIds, Func<DayResult, EnergyTotals> getTotals) => new(
        days.Sum(day => getTotals(day).ImportedEnergy),
        days.Sum(day => getTotals(day).ExportedEnergy),
        days.Sum(day => getTotals(day).Cost),
        days.Sum(day => getTotals(day).PvEnergy),
        days.Sum(day => getTotals(day).BatteryChange),
        [.. loadIds.Select((loadId, index) => SumLoad(loadId, days.Select(day => getTotals(day).Loads[index])))]);

    private static LoadTotals SumLoad(string loadId, IEnumerable<LoadTotals> loads) => loads.Aggregate(
        new LoadTotals(loadId, new EnergySplit(), 0m),
        (sum, load) => new LoadTotals(
            loadId,
            new EnergySplit(
                sum.Energy.FromPv + load.Energy.FromPv,
                sum.Energy.FromBattery + load.Energy.FromBattery,
                sum.Energy.FromGrid + load.Energy.FromGrid),
            sum.MissingEnergy + load.MissingEnergy));

    private static TimeSpan SumTime(IReadOnlyCollection<DayAccumulator> days, Func<DayAccumulator, TimeSpan> getTime) =>
        new(days.Sum(day => getTime(day).Ticks));

    private static decimal GetShare(TimeSpan part, TimeSpan whole) => whole > TimeSpan.Zero ? (decimal)part.Ticks / whole.Ticks : 0m;

    // Without anything left, the sign is wrong all the time.
    private static decimal GetNegativeShare(decimal negativeEnergy, decimal energy) => energy switch
    {
        > 0m => negativeEnergy / energy,
        _ => negativeEnergy > 0m ? 1m : 0m
    };
}
