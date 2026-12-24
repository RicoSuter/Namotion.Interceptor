using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Control.Steering;

/// <summary>
/// The power that a setpoint allows.
/// </summary>
internal static class SetpointPower
{
    /// <summary>
    /// Gets the most in W that a device draws with a setpoint. By itself, it can draw its maximum, and 0 when that is not known.
    /// </summary>
    public static decimal Get(LoadSetpoint setpoint, LoadPowerModel? model) => setpoint.Kind switch
    {
        LoadSetpointKind.Off => 0m,
        LoadSetpointKind.Power => setpoint.Power,
        _ => model?.MaximumPower ?? 0m
    };
}
