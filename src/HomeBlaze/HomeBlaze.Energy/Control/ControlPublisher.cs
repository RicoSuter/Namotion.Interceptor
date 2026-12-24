using HomeBlaze.Energy.Control.Circuits;
using HomeBlaze.Energy.Control.Notices;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Control;

/// <summary>
/// Shows the control in the state of the manager and its loads.
/// </summary>
internal static class ControlPublisher
{
    /// <summary>
    /// Publishes the state after a step.
    /// </summary>
    public static void Publish(EnergyManager manager, ControlStatus status, ManagedLoads loads)
    {
        var isGivingBack = loads.All.Any(load => load.State == LoadControlState.GivingBack);
        manager.Control = status.State == ControlState.Off && isGivingBack ? ControlState.GivingBack : status.State;
        var overview = new LoadOverview(manager, loads);
        var notices = Select([status.Notice, FindRemoved(overview), .. overview.Missing, .. FindUnprotectedCircuits(manager, status.State, overview)]);
        manager.ControlNotices = Replace(manager.ControlNotices, notices);
        manager.ControlMessage = Join(notices);
        foreach (var (name, settings) in manager.Loads)
        {
            if (settings is not null && overview.IsKeptOffByFormerManager(settings))
            {
                (settings.Control, settings.RequestedPower) = (LoadControlState.KeptOff, 0m);
                (settings.ControlReason, settings.ControlReasonUntil) = (null, null);
                Publish(settings, [LoadNotices.KeptOff]);
            }
            else if (settings is not null)
            {
                Publish(settings, overview.Find(name, settings), name, overview);
            }
        }
    }

    private static void Publish(FlexibleLoadAdapter settings, ManagedLoad? load, string name, LoadOverview overview)
    {
        settings.Control = load?.State ?? LoadControlState.NotControlled;
        settings.RequestedPower = GetRequestedPower(load);
        settings.ControlReason = load?.Reason?.Kind;
        settings.ControlReasonUntil = load?.Reason?.Until;
        Publish(
            settings,
            Select([load is null ? null : overview.FindWaiting(load), .. load is null ? [] : FindNotices(load), overview.FindProblem(name)]));
    }

    private static void Publish(FlexibleLoadAdapter settings, ControlNotice[] notices)
    {
        settings.ControlNotices = Replace(settings.ControlNotices, notices);
        settings.ControlMessage = Join(notices);
    }

    // It asks the library of the device, and one that throws must not keep what is shown of the others. The notice of the manager names the error.
    private static IEnumerable<ControlNotice?> FindNotices(ManagedLoad load)
    {
        try
        {
            return LoadNotices.Create(load);
        }
        catch (Exception)
        {
            return [];
        }
    }

    private static IEnumerable<ControlNotice> FindUnprotectedCircuits(EnergyManager manager, ControlState state, LoadOverview overview) =>
        UnprotectedCircuits.HasAny(manager)
            ? UnprotectedCircuits.Find(manager.Circuits, [.. UncontrolledLoadFinder.Find(manager, overview)], state, manager.Site.Voltage)
            : [];

    private static decimal? GetRequestedPower(ManagedLoad? load) => load switch
    {
        { State: LoadControlState.KeptOff } => 0m,
        { Setpoint: { Kind: not LoadSetpointKind.Normal, Power: var power } } => power,
        _ => null
    };

    // Their own entry does not exist anymore.
    private static ControlNotice? FindRemoved(LoadOverview overview)
    {
        var paths = overview.Removed.ToArray();
        return paths.Length == 0
            ? null
            : new ControlNotice(ControlNoticeKind.Information, ControlTexts.StillGivingBack, string.Join(", ", paths));
    }

    // The same text can be the reason and the last error.
    private static ControlNotice[] Select(IEnumerable<ControlNotice?> notices) =>
        [.. notices.OfType<ControlNotice>().DistinctBy(notice => notice.Text)];

    private static string? Join(ControlNotice[] notices) =>
        notices.Length == 0 ? null : string.Join(" ", notices.Select(notice => notice.Details is null ? notice.Text : $"{notice.Text} ({notice.Details})"));

    // Every step creates the same ones again, which is no change for whoever shows them.
    private static ControlNotice[] Replace(ControlNotice[] current, ControlNotice[] next) =>
        current.AsSpan().SequenceEqual(next) ? current : next;
}
