namespace HomeBlaze.Energy.Allocation;

/// <summary>
/// Decides whether a load keeps its previous power, because a change is too early or too small. It never does when its circuits have no room for it.
/// </summary>
internal static class LoadChangeRule
{
    /// <summary>Whether the last change is too recent for another one, whatever the new power.</summary>
    public static bool IsHeldByInterval(DateTimeOffset now, ActiveLoad load) =>
        load.PreviousPower is { } previous && now < load.State.ChangedAt + load.Input.Options.ChangeInterval && load.FitsCircuits(previous);

    /// <summary>Whether the change from the previous power to <see cref="ActiveLoad.Power"/> is too small. A change to or from the maximum power never is.</summary>
    public static bool IsHeldByThreshold(ActiveLoad load)
    {
        if (load.PreviousPower is not { } previous || previous == load.Power)
        {
            return false;
        }

        // The last step to the maximum can be smaller than the threshold, which would then keep the load off its maximum or at it for good.
        var maximum = load.MaximumPower;
        return previous != maximum &&
            load.Power != maximum &&
            Math.Abs(load.Power - previous) < load.Input.Options.ChangeThreshold &&
            load.FitsCircuits(previous);
    }
}
