namespace HomeBlaze.Abstractions.Devices.Climate;

/// <summary>
/// The mode a thermostat runs in. An unknown mode is null.
/// </summary>
public enum ThermostatMode
{
    Off,
    Heat,
    Cool,

    /// <summary>
    /// Heats below the heating setpoint and cools above the cooling setpoint, the Auto mode of Matter and heat_cool of
    /// Home Assistant. It does not mean following a schedule.
    /// </summary>
    HeatCool,

    /// <summary>A mode the other members do not name, such as fan only, dry or sleep. It cannot be set.</summary>
    Other
}
