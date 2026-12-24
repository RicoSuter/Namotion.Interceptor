using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Control.Notices;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Control;

/// <summary>
/// Finds what an owner should know about a device that the manager owns.
/// </summary>
internal static class LoadNotices
{
    /// <summary>
    /// The device keeps what the manager has set although it does not control it.
    /// </summary>
    public static readonly ControlNotice KeptOff = Explain(ControlTexts.KeptOff);

    /// <summary>
    /// Creates the notices of a device, the most important ones first.
    /// </summary>
    public static IEnumerable<ControlNotice?> Create(ManagedLoad load)
    {
        var isUnreachable = load is { Measurement.ReadAt: null, State: not (LoadControlState.NotControlled or LoadControlState.LeftToOwner) };
        return
        [
            isUnreachable ? Explain(ControlTexts.Unreachable) : CreateForProblem(load),
            load.State == LoadControlState.KeptOff ? KeptOff : null,
            isUnreachable ? null : CreateForState(load),
            load.Status.IsLimitChangedByOthers ? new ControlNotice(ControlNoticeKind.Warning, ControlTexts.LimitChanged(load.Setup?.Settings, GetLimit(load))) : null
        ];
    }

    private static ControlNotice? CreateForProblem(ManagedLoad load)
    {
        if (load.Controller.Problem is not { } problem)
        {
            return null;
        }

        return load.Condition.IsSavingFailing
            ? new ControlNotice(ControlNoticeKind.Information, ControlTexts.SavingFailed, problem)
            : new ControlNotice(ControlNoticeKind.Warning, ControlTexts.CommandFailed, problem);
    }

    private static ControlNotice? CreateForState(ManagedLoad load) => load switch
    {
        { State: LoadControlState.LeftToOwner } => Explain(ControlTexts.LeftToOwner(load.Setup?.Settings)),
        { Condition.IsSavingFailing: true } => null,
        { State: LoadControlState.Refused } => Explain(ControlTexts.Refused),
        _ => CreateForSteering(load)
    };

    private static ControlNotice? CreateForSteering(ManagedLoad load) => load switch
    {
        { IsDataMissing: true, Setup.Settings: { } settings } => new ControlNotice(
            ControlNoticeKind.Information, ControlTexts.DataMissing(settings, load.Reading?.Missing is not null), load.Reading?.Missing?.Message),
        { IsStartWaiting: true } => Explain(ControlTexts.StartWaiting),
        { Condition: { IsSteerable: true, DidNotStart: true } } => Explain(ControlTexts.DidNotStart),

        // Without a car there is nothing else to say.
        { Setup: { } setup } when setup.Settings.IsPluggedIn != false && setup.Load.StatusReason is { } reason => Explain(reason),
        _ => null
    };

    private static decimal? GetLimit(ManagedLoad load) => (load.Status.PowerModel as ContinuousPowerModel)?.MaximumPower;

    private static ControlNotice Explain(string text) => new(ControlNoticeKind.Information, text);
}
