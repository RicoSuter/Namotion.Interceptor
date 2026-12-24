using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Results.Profiles;

namespace HomeBlaze.Energy.Blazor.Timelines.Stretches;

/// <summary>Combines the periods of a car on a day into what an owner sees as one stretch.</summary>
internal static class StretchGrouping
{
    private const decimal MinimumPowerChange = 1000m;
    private const decimal MinimumPowerChangeShare = 0.2m;

    /// <param name="periods">The periods of one load, in their order.</param>
    /// <param name="classify">Gets the session, the source and the kind of a period.</param>
    /// <param name="detail">How fine the stretches are.</param>
    public static IReadOnlyList<StretchGroup> Create(
        IEnumerable<LoadPeriod> periods, Func<LoadPeriod, (SessionResult? Session, TimelineSource Source, StretchKind Kind)> classify, StretchDetail detail)
    {
        var groups = new List<StretchGroup>();
        foreach (var period in periods)
        {
            var (session, source, kind) = classify(period);
            groups.Add(new StretchGroup(period, session, source, kind));
        }

        for (var index = groups.Count - 2; index >= 0; index--)
        {
            CombineWhen(groups, index, IsSame);
        }

        CombineShortCharging(groups, detail.MinimumDuration);
        CombinePauses(groups, detail.MaximumPause);
        return groups;
    }

    // The shortest first, so that the result does not depend on which end it starts from.
    private static void CombineShortCharging(List<StretchGroup> groups, TimeSpan minimumDuration)
    {
        while (FindShortest(groups, minimumDuration) is { } index)
        {
            var hasPrevious = index > 0 && IsCharging(groups[index - 1], groups[index]);
            var hasNext = index < groups.Count - 1 && IsCharging(groups[index], groups[index + 1]);
            var first = hasPrevious && !(hasNext && groups[index + 1].Duration > groups[index - 1].Duration) ? index - 1 : index;
            Combine(groups, first);

            // What was between them can have been their only difference.
            CombineWhen(groups, first, IsSame);
            CombineWhen(groups, first - 1, IsSame);
        }
    }

    private static int? FindShortest(List<StretchGroup> groups, TimeSpan minimumDuration)
    {
        int? shortest = null;
        for (var index = 0; index < groups.Count; index++)
        {
            var hasNeighbor = (index > 0 && IsCharging(groups[index - 1], groups[index]))
                || (index < groups.Count - 1 && IsCharging(groups[index], groups[index + 1]));
            if (hasNeighbor && groups[index].Duration < (shortest is { } other ? groups[other].Duration : minimumDuration))
            {
                shortest = index;
            }
        }

        return shortest;
    }

    private static void CombinePauses(List<StretchGroup> groups, TimeSpan maximumPause)
    {
        // From the end, so a stretch that was just combined is the one after the next pause.
        for (var index = groups.Count - 3; index >= 0; index--)
        {
            if (index + 2 >= groups.Count)
            {
                continue;
            }

            var (before, pause, after) = (groups[index], groups[index + 1], groups[index + 2]);
            if ((before.Kind, pause.Kind, after.Kind) is (StretchKind.Charging, StretchKind.Waiting, StretchKind.Charging)
                && pause.Duration < maximumPause
                && before.IsFollowedBy(pause)
                && pause.IsFollowedBy(after))
            {
                Combine(groups, index);
                Combine(groups, index);
            }
        }
    }

    private static void CombineWhen(List<StretchGroup> groups, int index, Func<StretchGroup, StretchGroup, bool> condition)
    {
        if (index >= 0 && index < groups.Count - 1 && condition(groups[index], groups[index + 1]))
        {
            Combine(groups, index);
        }
    }

    private static void Combine(List<StretchGroup> groups, int index)
    {
        groups[index].Append(groups[index + 1]);
        groups.RemoveAt(index + 1);
    }

    private static bool IsCharging(StretchGroup group, StretchGroup next) =>
        group.Kind == StretchKind.Charging && next.Kind == StretchKind.Charging && group.IsFollowedBy(next);

    private static bool IsSame(StretchGroup group, StretchGroup next)
    {
        if (group.Kind != next.Kind || !group.IsFollowedBy(next))
        {
            return false;
        }

        // Why a car waits can change often, but for an owner it waits.
        return group.Kind != StretchKind.Charging || IsSameCharging(group, next);
    }

    private static bool IsSameCharging(StretchGroup group, StretchGroup next)
    {
        // Only without a reason on both sides does the power decide, because the manager can be switched on or off meanwhile.
        var (reason, nextReason) = (GetMainReason(group), GetMainReason(next));
        if (reason is not null || nextReason is not null)
        {
            return reason == nextReason;
        }

        var (power, nextPower) = (GetAveragePower(group), GetAveragePower(next));
        return Math.Abs(power - nextPower) < Math.Max(MinimumPowerChange, MinimumPowerChangeShare * Math.Max(power, nextPower));
    }

    private static LoadReasonKind? GetMainReason(StretchGroup group) =>
        group.Periods.GroupBy(period => period.Reason).MaxBy(periods => periods.Sum(period => (period.To - period.From).Ticks))!.Key;

    private static decimal GetAveragePower(StretchGroup group) =>
        group.Periods.Sum(period => period.Energy.Total) * TimeSpan.TicksPerHour / group.Duration.Ticks;
}
