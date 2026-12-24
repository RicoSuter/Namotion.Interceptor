using System.Collections.Immutable;
using HomeBlaze.Energy.Blazor.Sessions;
using HomeBlaze.Energy.Blazor.Texts;
using HomeBlaze.Energy.Blazor.Timelines.Stretches;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Results.Profiles;
using HomeBlaze.Energy.Simulation.House;

namespace HomeBlaze.Energy.Blazor.Timelines;

/// <summary>Builds the two timelines of a day from the results.</summary>
internal sealed class DayTimelineBuilder
{
    private static readonly TimeSpan MinimumGap = TimeSpan.FromMinutes(30);

    private readonly SimulationComparison _results;
    private readonly ActiveTime _activeTime;
    private readonly int _index;
    private readonly int _loadCount;
    private readonly ImmutableArray<string> _loadIds;
    private readonly ImmutableArray<string> _shownLoadIds;

    private DayTimelineBuilder(SimulationComparison results, int index, HashSet<string> hiddenLoadIds)
    {
        _results = results;
        _activeTime = ActiveTime.Create(results);
        _index = index;

        var profile = results.DayProfiles[index];
        _loadCount = profile.Real.Loads.Length;
        _loadIds = [.. Enumerable.Range(0, _loadCount)
            .Where(load => GetPeriods(isWithManager: false, index, load).Concat(GetPeriods(isWithManager: true, index, load)).Any())
            .Select(GetLoadId)];
        _shownLoadIds = [.. _loadIds.Where(loadId => !hiddenLoadIds.Contains(loadId))];
        if (_shownLoadIds.IsEmpty)
        {
            _shownLoadIds = _loadIds;
        }
    }

    /// <param name="results">The results.</param>
    /// <param name="index">The index of the day in <see cref="SimulationComparison.DayProfiles"/>.</param>
    /// <param name="hiddenLoadIds">
    /// The chargers that are left out, unless the day has no other one. They are still in <see cref="DayTimeline.LoadIds"/>.
    /// </param>
    public static DayTimeline Create(SimulationComparison results, int index, HashSet<string> hiddenLoadIds) =>
        new DayTimelineBuilder(results, index, hiddenLoadIds).Create();

    private DayTimeline Create()
    {
        var profile = _results.DayProfiles[_index];
        var (from, to) = (profile.Start, Min(profile.Start + profile.PvPower.Length * DayProfile.Interval, _results.To));
        var sessions = _results.Sessions
            .Where(session => session.PluggedInAt < to && !(session.UnpluggedAt <= from) && _shownLoadIds.Contains(session.LoadId))
            .ToImmutableArray();
        var ended = sessions.Where(session => session.UnpluggedAt <= to).ToArray();
        return new DayTimeline(
            from,
            to,
            _loadIds,
            _shownLoadIds,
            _results.From,
            sessions,
            CreateColumn(from, to, isWithManager: false, ended),
            CreateColumn(from, to, isWithManager: true, ended),
            GetGaps(profile, to),
            IsRecorded: !profile.PvPower.All(float.IsNaN));
    }

    private TimelineColumn CreateColumn(DateTimeOffset from, DateTimeOffset to, bool isWithManager, SessionResult[] ended)
    {
        var shown = Enumerable.Range(0, _loadCount).Where(index => _shownLoadIds.Contains(GetLoadId(index))).ToArray();
        var periods = shown.SelectMany(index => GetPeriods(isWithManager, _index, index)).ToArray();
        var (switches, wasActive) = (_activeTime.GetSwitches(from, to), _activeTime.Contains(from));
        var titleWithoutManager = switches.IsEmpty && !wasActive ? VariantText.Real : VariantText.WithoutManager;
        return new TimelineColumn(
            isWithManager ? VariantText.WithManager : titleWithoutManager,
            BeginsReal: isWithManager == wasActive,
            switches,
            CreateStretches(StretchDetail.Timeline),
            CreateStretches(StretchDetail.Parts),
            new EnergySplit(
                periods.Sum(period => period.Energy.FromPv),
                periods.Sum(period => period.Energy.FromBattery),
                periods.Sum(period => period.Energy.FromGrid)),
            periods.Sum(period => period.GetCost(_results.AverageImportPrice).Total),
            ended.Select(SessionSides.Create).Sum(sides => (isWithManager ? sides.WithManager : sides.WithoutManager).MissingEnergy));

        ImmutableArray<TimelineStretch> CreateStretches(StretchDetail detail) =>
            [.. shown.SelectMany(index => this.CreateStretches(isWithManager, index, detail)).OrderBy(stretch => stretch.From)];
    }

    private IEnumerable<TimelineStretch> CreateStretches(bool isWithManager, int loadIndex, StretchDetail detail)
    {
        var loadId = GetLoadId(loadIndex);
        var sessions = _results.Sessions.Where(session => session.LoadId == loadId).ToArray();
        var before = GetPeriods(isWithManager, _index - 1, loadIndex).LastOrDefault();
        var after = GetPeriods(isWithManager, _index + 1, loadIndex).FirstOrDefault();
        var groups = StretchGrouping.Create(GetPeriods(isWithManager, _index, loadIndex), period => Classify(isWithManager, loadIndex, sessions, period), detail);
        return groups.Select(group => new TimelineStretch(
            loadId,
            group.Session,
            group.Source,
            group.Kind,
            [.. group.Periods],
            BeganBefore: !StartedWithSimulation(group) && IsFromBefore(group, before),
            BeganBeforeSimulation: !StartedWithSimulation(group) && IsFromStartOfOldestDay(group) && group.Session?.PluggedInAt <= _results.From,
            ContinuesAfter: after is not null && after.From == group.To && after.IsCharging == group.Periods[^1].IsCharging,
            IsOngoing: group.To == _results.To && group.Session is { UnpluggedAt: null }));
    }

    // A simulated car that was already plugged in starts to charge exactly then.
    private bool StartedWithSimulation(StretchGroup group) =>
        !group.Source.IsReal && group.Kind == StretchKind.Charging && group.From <= _results.From;

    private bool IsFromBefore(StretchGroup group, LoadPeriod? before)
    {
        // The day before the oldest one is not kept, so there only the session says that the car came earlier.
        if (_index == 0)
        {
            return IsFromStartOfOldestDay(group) && (group.Session?.PluggedInAt < _results.DayProfiles[0].Start || group.Session?.PluggedInAt <= _results.From);
        }

        return before is not null && before.To == group.From && before.IsCharging == group.Periods[0].IsCharging;
    }

    // With its first values later, nobody knows what the car did until then.
    private bool IsFromStartOfOldestDay(StretchGroup group) =>
        _index == 0 && (group.From <= _results.DayProfiles[0].Start || group.From <= _results.From);

    private string GetLoadId(int loadIndex) => _results.DayProfiles[_index].Real.Loads[loadIndex].LoadId;

    // What really happened belongs to the side that it answers, and every variant has a new period at a switch.
    private TimelineSource GetSource(bool isWithManager, DateTimeOffset time)
    {
        if (_activeTime.Contains(time) == isWithManager)
        {
            return TimelineSource.Real;
        }

        return isWithManager ? TimelineSource.WithManager : TimelineSource.WithoutManager;
    }

    private IEnumerable<LoadPeriod> GetPeriods(bool isWithManager, int day, int loadIndex)
    {
        if (day < 0 || day >= _results.DayProfiles.Length)
        {
            return [];
        }

        TimelineSource[] sources = [TimelineSource.Real, isWithManager ? TimelineSource.WithManager : TimelineSource.WithoutManager];
        return sources
            .SelectMany(source => source.GetVariant(_results.DayProfiles[day]).Loads[loadIndex].Periods.Where(period => GetSource(isWithManager, period.From) == source))
            .OrderBy(period => period.From);
    }

    private (SessionResult? Session, TimelineSource Source, StretchKind Kind) Classify(
        bool isWithManager, int loadIndex, SessionResult[] sessions, LoadPeriod period)
    {
        // A charger can report its power shortly before the plug in and after the car has left.
        var session = Array.Find(sessions, session => session.PluggedInAt < period.To && !(session.UnpluggedAt <= period.From));
        var source = GetSource(isWithManager, period.From);
        if (period.IsCharging)
        {
            return (session, source, StretchKind.Charging);
        }

        var isFull = session is not null && period.From >= GetFullSince(source, session) && !(source.IsReal && IsHeldBack(session, loadIndex, period));
        return (session, source, isFull ? StretchKind.Full : StretchKind.Waiting);
    }

    private DateTimeOffset? GetFullSince(TimelineSource source, SessionResult session) =>
        source.IsReal ? FullCar.GetReallyFullSince(session, _results.To) : FullCar.GetFullSince(session, source.GetCharging(session));

    // Without a reason, a car that the energy manager had charged can still be paused, for example because the meter was missing.
    private bool IsHeldBack(SessionResult session, int loadIndex, LoadPeriod period)
    {
        if (period.Reason is { } reason)
        {
            return ReasonText.Waiting.Contains(reason);
        }

        return _activeTime.Contains(period.From) && Enumerable.Range(0, _index + 1)
            .SelectMany(day => _results.DayProfiles[day].Real.Loads[loadIndex].Periods)
            .LastOrDefault(other => other.IsCharging && other.From < period.From && other.From >= session.PluggedInAt) is not { Reason: null };
    }

    private static ImmutableArray<(DateTimeOffset From, DateTimeOffset To)> GetGaps(DayProfile profile, DateTimeOffset to)
    {
        var gaps = ImmutableArray.CreateBuilder<(DateTimeOffset From, DateTimeOffset To)>();
        var start = profile.Start;
        for (var index = 0; index <= profile.PvPower.Length; index++)
        {
            if (index < profile.PvPower.Length && float.IsNaN(profile.PvPower[index]))
            {
                continue;
            }

            // Everything from the last recorded interval to this one is missing.
            var end = Min(profile.Start + index * DayProfile.Interval, to);
            if (end - start >= MinimumGap)
            {
                gaps.Add((start, end));
            }

            start = end + DayProfile.Interval;
        }

        return gaps.ToImmutable();
    }

    private static DateTimeOffset Min(DateTimeOffset first, DateTimeOffset second) => first < second ? first : second;
}
