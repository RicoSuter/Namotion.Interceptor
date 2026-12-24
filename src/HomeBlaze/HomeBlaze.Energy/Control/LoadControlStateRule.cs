using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Control;

/// <summary>
/// Decides what the manager does with a device, for its owner.
/// </summary>
internal static class LoadControlStateRule
{
    /// <summary>
    /// Gets the state of a device.
    /// </summary>
    public static LoadControlState GetState(ManagedLoad load) => load switch
    {
        { Setup: null } => GetStateWithoutControl(load),
        { Condition.IsLeftToOwner: true } => LoadControlState.LeftToOwner,
        { Condition.IsRefused: true } => LoadControlState.Refused,
        { Setpoint: null, Condition.IsSteerable: false, Controller.HasOpenChanges: true } => LoadControlState.KeptOff,
        { Setpoint.Kind: LoadSetpointKind.Normal } => load.Controller.IsGivenBack ? LoadControlState.NotControlled : LoadControlState.GivingBack,
        { Condition.IsSteerable: false } => LoadControlState.NotControlled,
        _ => load.Controller.HasOpenChanges ? LoadControlState.Steering : LoadControlState.TakingOver
    };

    /// <summary>
    /// Whether a device can draw what it wants now, because the manager does not limit it. False without a car and for a device that is switched off.
    /// </summary>
    public static bool IsUncontrolled(ManagedLoad load)
    {
        var staysOff = (load.Condition.IsLeftToOwner && load.Status.IsSwitchedOffByOthers) || (load.Setpoint is null && load.Controller.HasOpenChanges);
        var isFree = load.Setup is null || (load.HasSession && !load.Condition.IsSteerable);
        return isFree && !staysOff;
    }

    private static LoadControlState GetStateWithoutControl(ManagedLoad load)
    {
        if (load.Controller.IsGivenBack || (load.Setpoint is null && !load.Controller.Saved.IsKeptOff))
        {
            return LoadControlState.NotControlled;
        }

        return load.Setpoint is null ? LoadControlState.KeptOff : LoadControlState.GivingBack;
    }
}
