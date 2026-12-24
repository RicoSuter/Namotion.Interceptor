namespace HomeBlaze.Energy.Allocation;

/// <summary>
/// The order in which loads get surplus. It does not depend on the order of the input.
/// </summary>
internal static class LoadOrder
{
    /// <summary>
    /// Sorts by priority, the lowest number first. Loads with the same priority form a group, in which the running loads come first,
    /// the one ready longest before the others. The waiting loads follow, the lowest fill level first, or the one ready longest
    /// first when the level of any of them is unknown. The id decides between equal loads.
    /// </summary>
    public static void Sort(Span<ActiveLoad> loads)
    {
        // Running loads ignore the level: it changes while they run, and a changed order would pass the stop delay from one load to another.
        loads.Sort(CompareByReadySince);

        for (var start = 0; start < loads.Length;)
        {
            var group = loads[start..GetGroupEnd(loads, start)];
            start += group.Length;

            var waiting = group[CountRunning(group)..];
            if (AreAllLevelsKnown(waiting))
            {
                waiting.Sort(CompareByFillLevel);
            }
        }
    }

    /// <summary>The index after the last load of the group that begins at <paramref name="start"/>, in sorted loads.</summary>
    public static int GetGroupEnd(ReadOnlySpan<ActiveLoad> loads, int start)
    {
        var end = start + 1;
        while (end < loads.Length && loads[end].Input.Priority == loads[start].Input.Priority)
        {
            end++;
        }

        return end;
    }

    private static int CountRunning(ReadOnlySpan<ActiveLoad> group)
    {
        var count = 0;
        while (count < group.Length && group[count].State.IsRunning)
        {
            count++;
        }

        return count;
    }

    private static bool AreAllLevelsKnown(ReadOnlySpan<ActiveLoad> loads)
    {
        foreach (var load in loads)
        {
            if (load.Input.FillLevel is null)
            {
                return false;
            }
        }

        return true;
    }

    private static int CompareByReadySince(ActiveLoad first, ActiveLoad second)
    {
        var result = first.Input.Priority.CompareTo(second.Input.Priority);
        if (result == 0)
        {
            result = second.State.IsRunning.CompareTo(first.State.IsRunning);
        }

        if (result == 0)
        {
            result = Nullable.Compare(first.State.ReadySince, second.State.ReadySince);
        }

        return result != 0 ? result : string.CompareOrdinal(first.Input.Id, second.Input.Id);
    }

    private static int CompareByFillLevel(ActiveLoad first, ActiveLoad second)
    {
        var result = Nullable.Compare(first.Input.FillLevel, second.Input.FillLevel);
        return result != 0 ? result : CompareByReadySince(first, second);
    }
}
