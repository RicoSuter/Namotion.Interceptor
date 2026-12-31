namespace HomeBlaze.Abstractions.Devices.Climate;

/// <summary>
/// What a thermostat currently runs. An unknown state is null.
/// </summary>
public enum ThermostatRunningState
{
    Idle,
    Heating,
    Cooling,

    /// <summary>Only the fan runs.</summary>
    Fan
}
