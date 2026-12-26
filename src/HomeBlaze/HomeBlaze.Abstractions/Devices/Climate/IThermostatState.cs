using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Sensors;

namespace HomeBlaze.Abstractions.Devices.Climate;

/// <summary>
/// State of a thermostat; <see cref="ITemperatureSensor.Temperature"/> is the temperature it controls.
/// </summary>
[SubjectAbstraction]
[Description("Reports the temperature, the heating and cooling setpoints, the mode and the running state of a thermostat.")]
public interface IThermostatState : ITemperatureSensor
{
    /// <summary>
    /// The temperature in degrees Celsius that the thermostat heats to in <see cref="ThermostatMode.Heat"/> and <see cref="ThermostatMode.HeatCool"/>, or null when it cannot heat.
    /// </summary>
    [State(Unit = StateUnit.DegreeCelsius, Position = 165)]
    [Category("Climate")]
    decimal? HeatingSetpoint { get; }

    /// <summary>
    /// The temperature in degrees Celsius that the thermostat cools to in <see cref="ThermostatMode.Cool"/> and <see cref="ThermostatMode.HeatCool"/>, or null when it cannot cool.
    /// </summary>
    [State(Unit = StateUnit.DegreeCelsius, Position = 166)]
    [Category("Climate")]
    decimal? CoolingSetpoint { get; }

    /// <summary>
    /// The mode the thermostat runs in, or null when it is unknown.
    /// </summary>
    [State(IsDiscrete = true, Position = 167)]
    [Category("Climate")]
    ThermostatMode? ThermostatMode { get; }

    /// <summary>
    /// What the thermostat currently runs, or null when it is unknown.
    /// </summary>
    [State(IsDiscrete = true, Position = 168)]
    [Category("Climate")]
    ThermostatRunningState? ThermostatRunningState { get; }
}
