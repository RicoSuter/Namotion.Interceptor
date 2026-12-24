using HomeBlaze.Energy.Blazor.Editing.Drafts;

namespace HomeBlaze.Energy.Blazor.Editing.Wallboxes;

/// <summary>Orders wallboxes by who gets the sun first. Those with the same number share it.</summary>
internal static class LoadRanking
{
    /// <summary>Groups the wallboxes by their number, the first ones first.</summary>
    public static IReadOnlyList<IReadOnlyList<ChargerLoadDraft>> GetGroups(IEnumerable<ChargerLoadDraft> loads) =>
        [.. loads.GroupBy(load => load.Priority).OrderBy(group => group.Key).Select(IReadOnlyList<ChargerLoadDraft> (group) => [.. group])];

    /// <summary>Whether the wallbox can come earlier than it does.</summary>
    public static bool CanMoveUp(IReadOnlyCollection<ChargerLoadDraft> loads, ChargerLoadDraft load) =>
        loads.Any(other => other != load && other.Priority <= load.Priority);

    /// <summary>Whether the wallbox can come later than it does.</summary>
    public static bool CanMoveDown(IReadOnlyCollection<ChargerLoadDraft> loads, ChargerLoadDraft load) =>
        loads.Any(other => other != load && other.Priority >= load.Priority);

    /// <summary>Lets a wallbox come before those that it shares the sun with, or share it with those that come before it.</summary>
    public static void MoveUp(IReadOnlyCollection<ChargerLoadDraft> loads, ChargerLoadDraft load) => Move(loads, load, step: -1);

    /// <summary>Lets a wallbox come after those that it shares the sun with, or share it with those that come after it.</summary>
    public static void MoveDown(IReadOnlyCollection<ChargerLoadDraft> loads, ChargerLoadDraft load) => Move(loads, load, step: 1);

    private static void Move(IReadOnlyCollection<ChargerLoadDraft> loads, ChargerLoadDraft load, int step)
    {
        var groups = GetGroups(loads).Select(group => group.ToList()).ToList();
        var index = groups.FindIndex(group => group.Contains(load));
        var isAlone = groups[index].Count == 1;
        if (isAlone && (index + step < 0 || index + step >= groups.Count))
        {
            return;
        }

        if (isAlone)
        {
            load.Priority = groups[index + step][0].Priority;
            return;
        }

        groups[index].Remove(load);
        groups.Insert(step < 0 ? index : index + 1, [load]);

        // Only the groups that have no number between their neighbors get another one.
        int? previous = null;
        foreach (var group in groups)
        {
            var number = previous is { } last && group[0].Priority <= last ? last + 1 : group[0].Priority;
            group.ForEach(member => member.Priority = number);
            previous = number;
        }
    }
}
