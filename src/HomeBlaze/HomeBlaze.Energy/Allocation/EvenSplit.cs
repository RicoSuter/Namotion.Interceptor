using HomeBlaze.Energy.Allocation.Circuits;

namespace HomeBlaze.Energy.Allocation;

/// <summary>
/// Splits power evenly between the sharing loads of one group, within the limits of their circuits.
/// </summary>
internal static class EvenSplit
{
    // Rounding up this much above a power gives the next step of a load. With even smaller steps it gives some steps at once, which are still tiny.
    private const decimal SmallestRaise = 0.001m;

    /// <summary>Splits the remaining power in W, starting from the minimum of every load, and returns what no load can use.</summary>
    public static decimal Split(ReadOnlySpan<ActiveLoad> group, decimal remaining)
    {
        foreach (var load in group)
        {
            if (load.IsSharing)
            {
                load.BeginSplit();
            }
        }

        // What a load cannot use of its share, because of its maximum, its steps or its circuits, is split again between the others.
        // Loads without room leave first. Otherwise the few W left in their circuit would be the share of the others, round after round.
        while (remaining > 0 && StopLoadsWithoutRoom(group, remaining) is > 0 and var count)
        {
            CircuitSharing.SetShares(group, remaining / count);
            var taken = RaiseWithinShare(group);
            if (taken <= 0)
            {
                taken = RaiseByOneStep(group, remaining);
            }

            if (taken <= 0)
            {
                break;
            }

            remaining -= taken;
        }

        return remaining;
    }

    /// <summary>Takes the loads out whose circuits have no room for their next step, and returns how many can still rise. The others only take more room.</summary>
    private static int StopLoadsWithoutRoom(ReadOnlySpan<ActiveLoad> group, decimal remaining)
    {
        var count = 0;
        foreach (var load in group)
        {
            if (load.CanRise)
            {
                var next = GetNextStep(load, SmallestRaise);
                if (load.CanRaiseTo(next))
                {
                    count++;
                }
                else
                {
                    load.StopRising(isLimitedByCircuit: next - load.Power <= remaining);
                }
            }
        }

        return count;
    }

    private static decimal RaiseWithinShare(ReadOnlySpan<ActiveLoad> group)
    {
        var taken = 0m;
        foreach (var load in group)
        {
            if (load.CanRise)
            {
                taken += load.RaiseTo(Limit(load, load.Model.RoundDown(load.Power + load.Share.GetValueOrDefault())));
            }
        }

        return taken;
    }

    /// <summary>Gives one step to each load in order while the remaining power and the circuits cover it. No load may be able to rise within its share.</summary>
    private static decimal RaiseByOneStep(ReadOnlySpan<ActiveLoad> group, decimal remaining)
    {
        var taken = 0m;
        foreach (var load in group)
        {
            if (load.CanRise)
            {
                var next = GetNextStep(load, Math.Max(load.Share.GetValueOrDefault(), SmallestRaise));
                if (taken + next - load.Power <= remaining && load.CanRaiseTo(next))
                {
                    taken += load.RaiseTo(next);
                }
            }
        }

        return taken;
    }

    private static decimal GetNextStep(ActiveLoad load, decimal raise) => Limit(load, load.Model.RoundUp(load.Power + raise));

    // A raise never lowers a load, also when a model rounds one of its own powers to the step below. Otherwise the split might not end.
    private static decimal Limit(ActiveLoad load, decimal power) => Math.Max(load.Power, Math.Min(power, load.MaximumPower));
}
