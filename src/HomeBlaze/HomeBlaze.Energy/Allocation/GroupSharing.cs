namespace HomeBlaze.Energy.Allocation;

/// <summary>
/// Shares what is left above the minimum powers evenly between the loads of one group.
/// </summary>
internal static class GroupSharing
{
    /// <summary>
    /// Sets the power of the loads that take part in sharing. A load that the change threshold keeps at its previous power takes that power,
    /// whatever its share is, and the others share what is really left. A load that draws less than its share gets it as setpoint,
    /// and the others also share what it does not draw.
    /// </summary>
    /// <param name="group">The loads of the group in their order.</param>
    /// <param name="remaining">What in W of the surplus is left for this group and the next ones.</param>
    /// <returns>What remains for the next group. Below 0 when loads that keep their previous power take more than there was.</returns>
    public static decimal Share(ReadOnlySpan<ActiveLoad> group, decimal remaining)
    {
        // Every round takes one load out of the sharing, so this ends. Only one per round, because its power changes the shares
        // of the others: keeping all of them at once could exceed the surplus by the threshold of every load.
        while (true)
        {
            // A setpoint is only as high as the surplus covers when the load draws all of it, so its whole minimum counts here.
            var available = remaining - SumUnusedMinimumPowers(group);
            var rest = EvenSplit.Split(group, available);

            // Satisfied loads leave first, because what they do not draw can raise the others above their threshold.
            var settled = FindSatisfied(group) ?? (available > 0 ? FindHeldByThreshold(group) : null);
            if (settled is null)
            {
                return rest;
            }

            var keepsPreviousPower = available > 0 && LoadChangeRule.IsHeldByThreshold(settled);
            remaining -= settled.SettleAt(keepsPreviousPower ? settled.PreviousPower!.Value : settled.Power);
        }
    }

    private static decimal SumUnusedMinimumPowers(ReadOnlySpan<ActiveLoad> group)
    {
        var sum = 0m;
        foreach (var load in group)
        {
            if (load.IsSharing)
            {
                sum += load.UnusedMinimumPower;
            }
        }

        return sum;
    }

    private static ActiveLoad? FindSatisfied(ReadOnlySpan<ActiveLoad> group)
    {
        foreach (var load in group)
        {
            if (load is { IsSharing: true, IsSatisfied: true })
            {
                return load;
            }
        }

        return null;
    }

    private static ActiveLoad? FindHeldByThreshold(ReadOnlySpan<ActiveLoad> group)
    {
        foreach (var load in group)
        {
            if (load.IsSharing && LoadChangeRule.IsHeldByThreshold(load))
            {
                return load;
            }
        }

        return null;
    }
}
