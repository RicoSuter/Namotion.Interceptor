using System.Collections.Immutable;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Results.Profiles;
using HomeBlaze.Energy.Results.RealManager;

namespace HomeBlaze.Energy.Blazor.Timelines;

/// <summary>
/// The times in which the energy manager really controlled the cars, as an owner sees them: a restart or a time without any recorded values does not switch it off.
/// </summary>
internal sealed class ActiveTime
{
    private static readonly TimeSpan MaximumInterruption = TimeSpan.FromMinutes(15);

    private readonly ImmutableArray<ActivePeriod> _periods;

    private ActiveTime(ImmutableArray<ActivePeriod> periods)
    {
        _periods = periods;
    }

    /// <summary>Whether the energy manager ever controlled the cars.</summary>
    public bool IsEmpty => _periods.IsEmpty;

    /// <summary>Creates the times of the results.</summary>
    public static ActiveTime Create(SimulationComparison results)
    {
        var periods = new List<ActivePeriod>();
        foreach (var period in results.ActivePeriods)
        {
            if (periods.Count > 0 && IsInterruption(results, periods[^1].To, period.From))
            {
                periods[^1] = periods[^1] with { To = period.To };
            }
            else
            {
                periods.Add(period);
            }
        }

        // Nobody knows more than the recorded values, so it already was on at their start and still is at their end.
        if (periods.Count > 0 && IsInterruption(results, results.CoveredFrom ?? results.From, periods[0].From))
        {
            periods[0] = periods[0] with { From = results.From };
        }

        if (periods.Count > 0 && IsInterruption(results, periods[^1].To, results.To))
        {
            periods[^1] = periods[^1] with { To = results.To };
        }

        return new ActiveTime([.. periods]);
    }

    /// <summary>Whether the energy manager controlled the cars at a time.</summary>
    public bool Contains(DateTimeOffset time) => _periods.Any(period => period.From <= time && time < period.To);

    /// <summary>Finds the switches within a time, without those at its start and its end.</summary>
    public ImmutableArray<ManagerSwitch> GetSwitches(DateTimeOffset from, DateTimeOffset to) =>
    [
        .. _periods
            .SelectMany(period => new[] { new ManagerSwitch(period.From, IsOn: true), new ManagerSwitch(period.To, IsOn: false) })
            .Where(change => change.Time > from && change.Time < to)
    ];

    private static bool IsInterruption(SimulationComparison results, DateTimeOffset from, DateTimeOffset to) =>
        to - from < MaximumInterruption || !HasRecordedValues(results, from, to);

    // The days before the kept ones are not shown, so there it does not matter.
    private static bool HasRecordedValues(SimulationComparison results, DateTimeOffset from, DateTimeOffset to) => results.DayProfiles
        .SelectMany(day => day.PvPower.Select((power, index) => (Start: day.Start + index * DayProfile.Interval, IsRecorded: !float.IsNaN(power))))
        .Any(interval => interval.IsRecorded && interval.Start >= from && interval.Start + DayProfile.Interval <= to);
}
