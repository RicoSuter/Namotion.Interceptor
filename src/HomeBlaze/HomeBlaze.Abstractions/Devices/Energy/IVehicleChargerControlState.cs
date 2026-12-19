using System.ComponentModel;

using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Abstractions.Devices.Energy;

/// <summary>
/// What a controller needs to know about an electric vehicle charger before it sends a command.
/// </summary>
[SubjectAbstraction]
[Description("Reports whether charging is paused and whether the charger can follow commands.")]
public interface IVehicleChargerControlState
{
    /// <summary>
    /// Whether charging is paused, whoever paused it, so that the vehicle gets no power until <see cref="IVehicleChargerController.ResumeChargingAsync"/>.
    /// False while the vehicle draws nothing for another reason, for example because it is full. Null when unknown.
    /// </summary>
    [State("Paused", IsDiscrete = true, Position = 103)]
    [Category("Charging")]
    bool? IsPaused { get; }

    /// <summary>
    /// Whether the charger can follow commands, or null when unknown, for example while it is offline.
    /// </summary>
    [State(IsDiscrete = true, Position = 105)]
    [Category("Charging")]
    VehicleChargerControlStatus? ControlStatus { get; }
}
