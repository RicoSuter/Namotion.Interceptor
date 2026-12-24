using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Loads;

/// <summary>
/// What a load can do now and what somebody else has set at its device.
/// </summary>
/// <param name="PowerModel">The powers that the load can draw now, or null while they are unknown. It can change at any time.</param>
/// <param name="IsSwitchedOffByOthers">
/// Whether somebody else has switched off the load, for example paused a charger. <see cref="LoadSetpointKind.Power"/> switches it on again, so do not
/// send it when this is to be respected. False while the load cannot tell who it was. It comes from a single reading, and a cloud can show an old state once
/// more, so wait for a second reading before you treat it as a decision of the owner.
/// </param>
/// <param name="IsLimitChangedByOthers">
/// Whether somebody else has changed the limit of the device since it is steered. From then on, the load never exceeds the new one, and gives the device
/// back with it.
/// </param>
/// <param name="IsSwitchedOff">
/// Whether the load itself has switched off its device and has not switched it on again, also when that has failed and the device is still off. Also true while
/// a <see cref="LoadSetpointKind.Power"/> waits until the device has shown a lower limit, which can take some minutes. That the device draws nothing then says
/// nothing about it.
/// </param>
internal sealed record LoadControlStatus(LoadPowerModel? PowerModel, bool IsSwitchedOffByOthers, bool IsLimitChangedByOthers, bool IsSwitchedOff)
{
    /// <summary>
    /// The <see cref="LoadChanges"/> with what the device has shown since, such as a new limit of its owner, or null when the load adds nothing to them. Save
    /// them while no setpoint is being applied, because some things are only certain after two readings.
    /// </summary>
    public LoadChanges? ObservedChanges { get; init; }

    /// <summary>
    /// Why nobody knows which device it is, so that it gets no command, or null.
    /// </summary>
    public Exception? SerialNumberError { get; init; }
}
