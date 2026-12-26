using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Abstractions.Devices.Climate;

/// <summary>
/// Combined interface for thermostats.
/// Composes IThermostatState (readable) and IThermostatController (commandable).
/// </summary>
[SubjectAbstraction]
[Description("Combined thermostat with state and control operations.")]
public interface IThermostat : IThermostatState, IThermostatController
{
}
