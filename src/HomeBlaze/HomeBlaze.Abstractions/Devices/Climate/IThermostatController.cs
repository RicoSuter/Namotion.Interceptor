using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Abstractions.Devices.Climate;

/// <summary>
/// Controls a thermostat. Implemented by the subject that implements <see cref="IThermostatState"/>.
/// </summary>
/// <remarks>
/// A command can complete before the state shows its effect.
/// </remarks>
[SubjectAbstraction]
[Description("Sets the heating and cooling setpoints and the mode of a thermostat.")]
public interface IThermostatController
{
    /// <summary>Sets <see cref="IThermostatState.HeatingSetpoint"/>.</summary>
    /// <param name="temperature">The temperature in degrees Celsius.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="ArgumentException">The temperature is outside the range or between the steps that the thermostat can represent.</exception>
    /// <exception cref="NotSupportedException">The thermostat cannot heat.</exception>
    /// <exception cref="InvalidOperationException">The command cannot be sent now, for example while the thermostat is not connected.</exception>
    [Operation(Title = "Set Heating Setpoint", Icon = "Whatshot", Position = 1)]
    [Category("Climate")]
    Task SetHeatingSetpointAsync([OperationParameter(Unit = StateUnit.DegreeCelsius)] decimal temperature, CancellationToken cancellationToken);

    /// <summary>Sets <see cref="IThermostatState.CoolingSetpoint"/>.</summary>
    /// <param name="temperature">The temperature in degrees Celsius.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="ArgumentException">The temperature is outside the range or between the steps that the thermostat can represent.</exception>
    /// <exception cref="NotSupportedException">The thermostat cannot cool.</exception>
    /// <exception cref="InvalidOperationException">The command cannot be sent now, for example while the thermostat is not connected.</exception>
    [Operation(Title = "Set Cooling Setpoint", Icon = "AcUnit", Position = 2)]
    [Category("Climate")]
    Task SetCoolingSetpointAsync([OperationParameter(Unit = StateUnit.DegreeCelsius)] decimal temperature, CancellationToken cancellationToken);

    /// <summary>Sets <see cref="IThermostatState.ThermostatMode"/>.</summary>
    /// <param name="mode">The mode; <see cref="ThermostatMode.Other"/> cannot be set.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="ArgumentException">The mode is <see cref="ThermostatMode.Other"/> or not defined.</exception>
    /// <exception cref="NotSupportedException">The thermostat does not have the mode.</exception>
    /// <exception cref="InvalidOperationException">The command cannot be sent now, for example while the thermostat is not connected.</exception>
    [Operation(Title = "Set Thermostat Mode", Icon = "Tune", Position = 3)]
    [Category("Climate")]
    Task SetThermostatModeAsync(ThermostatMode mode, CancellationToken cancellationToken);
}
