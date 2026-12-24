using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Control.Notices;
using HomeBlaze.Energy.Control.Ownership;
using HomeBlaze.Energy.Control.Setup;

namespace HomeBlaze.Energy.Control;

/// <summary>
/// How the control of a manager goes.
/// </summary>
/// <param name="State">The state.</param>
/// <param name="Notice">What the owner should know, or null.</param>
/// <param name="KeepsSetpoints">Whether the devices still do what was asked of them last, although the state is an error.</param>
internal sealed record ControlStatus(ControlState State, ControlNotice? Notice = null, bool KeepsSetpoints = false)
{
    /// <summary>
    /// What has happened, with the technical part, or null.
    /// </summary>
    public string? Message => Notice is { Details: { } details } ? $"{Notice.Text} ({details})" : Notice?.Text;

    /// <summary>
    /// Creates the status while another manager has a device or meter.
    /// </summary>
    public static ControlStatus Create(ClaimConflict conflict) => conflict.Owner.IsControlling
        ? new ControlStatus(ControlState.Error, new ControlNotice(ControlNoticeKind.Error, ControlTexts.UsedByOther(conflict.Owner.Title), conflict.Path))
        : new ControlStatus(
            ControlState.Starting, new ControlNotice(ControlNoticeKind.Information, ControlTexts.WaitingForOther(conflict.Owner.Title), conflict.Path));

    /// <summary>
    /// Creates the status while the manager controls devices, or waits for all of them.
    /// </summary>
    /// <param name="manager">The manager.</param>
    /// <param name="setup">Its configuration.</param>
    /// <param name="isDataMissing">Whether the surplus has not been known for some minutes.</param>
    /// <param name="problem">Why the surplus is not known now, or null.</param>
    public static ControlStatus Create(EnergyManager manager, ControlSetup setup, bool isDataMissing, string? problem)
    {
        var missing = setup.MissingLoads.IsEmpty ? null : new ControlNotice(ControlNoticeKind.Information, ControlTexts.WaitingForDevices(setup.MissingLoads));
        if (setup.Loads.IsEmpty)
        {
            return new ControlStatus(ControlState.Starting, missing);
        }

        return new ControlStatus(
            isDataMissing ? ControlState.DataMissing : ControlState.Active,
            problem is null ? missing : new ControlNotice(ControlNoticeKind.SurplusUnknown, ControlTexts.SurplusUnknown(manager, problem, isDataMissing), problem));
    }

    /// <summary>
    /// Creates the status of a control that cannot run for a known reason.
    /// </summary>
    public static ControlStatus CreateFailed(EnergyManager manager, Exception exception) => exception is EnergyConfigurationException
        ? new ControlStatus(
            ControlState.Error, new ControlNotice(ControlNoticeKind.InvalidConfiguration, ControlTexts.InvalidConfiguration(manager), exception.Message))
        : new ControlStatus(ControlState.Error).AddStorageProblem(manager, exception.Message);

    /// <summary>
    /// Creates the status of a control that fails for an unknown reason.
    /// </summary>
    /// <param name="manager">The manager.</param>
    /// <param name="message">What has happened.</param>
    /// <param name="keepsSetpoints">Whether the devices still do what was asked of them last.</param>
    public static ControlStatus CreateFailed(EnergyManager manager, string message, bool keepsSetpoints) => new(
        ControlState.Error,
        new ControlNotice(ControlNoticeKind.Error, keepsSetpoints ? ControlTexts.UnexpectedError(manager) : ControlTexts.LastingError(manager), message),
        keepsSetpoints);

    /// <summary>
    /// Adds that the saved files cannot be used, unless there is already something to say.
    /// </summary>
    public ControlStatus AddStorageProblem(EnergyManager manager, string? problem) => problem is null
        ? this
        : new ControlStatus(ControlState.Error, Notice ?? new ControlNotice(ControlNoticeKind.Error, ControlTexts.StorageFailed(manager), problem));
}
