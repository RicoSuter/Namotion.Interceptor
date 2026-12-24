namespace HomeBlaze.Energy.Allocation.Circuits;

/// <summary>
/// Finds how far the rising loads of a group can rise together, so that the first load does not use up a circuit.
/// </summary>
internal static class CircuitSharing
{
    /// <summary>
    /// Sets the <see cref="ActiveLoad.Share"/> of every rising load: the given share in W, or less when one of its circuits has less room.
    /// The loads of a circuit get the same, and what one of them cannot use because of its maximum or another circuit goes to the others.
    /// </summary>
    public static void SetShares(ReadOnlySpan<ActiveLoad> group, decimal share)
    {
        foreach (var load in group)
        {
            load.Share = null;
        }

        // Every round sets the share of at least one load, the one with the least room.
        while (FindLeastRoom(group, share) is { } least)
        {
            foreach (var load in group)
            {
                if (IsOpen(load) && (least == share || GetRoom(group, load) <= least))
                {
                    load.Share = least;
                }
            }
        }
    }

    private static decimal? FindLeastRoom(ReadOnlySpan<ActiveLoad> group, decimal share)
    {
        decimal? least = null;
        foreach (var load in group)
        {
            if (IsOpen(load))
            {
                least = Math.Min(least ?? share, GetRoom(group, load));
            }
        }

        return least;
    }

    private static bool IsOpen(ActiveLoad load) => load is { CanRise: true, Share: null };

    /// <summary>How far the load can rise in W when all open loads rise by the same.</summary>
    private static decimal GetRoom(ReadOnlySpan<ActiveLoad> group, ActiveLoad load)
    {
        if (load.Circuits.Circuit is null)
        {
            return decimal.MaxValue;
        }

        var room = load.MaximumPower - load.Power;
        for (var circuit = load.Circuits.Circuit; circuit is not null; circuit = circuit.Parent)
        {
            if (load.Circuits.IsLimitedBy(circuit))
            {
                room = Math.Min(room, GetEvenShare(group, circuit));
            }
        }

        return Math.Max(room, 0m);
    }

    private static decimal GetEvenShare(ReadOnlySpan<ActiveLoad> group, Circuit circuit)
    {
        var openLoads = new CircuitDemand();
        var sharedPower = new CircuitDemand();
        foreach (var load in group)
        {
            if (load.CanRise && load.Circuits.IsIn(circuit))
            {
                if (load.Share is { } share)
                {
                    sharedPower = sharedPower.Add(share, load.Circuits.Phases);
                }
                else
                {
                    openLoads = openLoads.Add(1m, load.Circuits.Phases);
                }
            }
        }

        return circuit.GetEvenShare(openLoads, sharedPower);
    }
}
