using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Abstractions.Devices.Energy;

/// <summary>
/// State interface for electric vehicle chargers.
/// </summary>
[SubjectAbstraction]
[Description("Electric vehicle charger state with charge level, power and phases, and whether charging is paused and the charger can follow commands.")]
public interface IVehicleChargerState : IChargingState
{
    /// <summary>
    /// The current charge level of the connected vehicle (0..1), or null when unknown.
    /// </summary>
    [State(Unit = StateUnit.Percent)]
    decimal? ChargeLevel { get; }

    /// <summary>
    /// Whether charging is paused, whoever paused it, so that the vehicle gets no power until <see cref="IVehicleChargerController.ResumeChargingAsync"/>.
    /// False while the vehicle draws nothing for another reason, for example because it is full. Null when unknown.
    /// </summary>
    [State("Paused", IsDiscrete = true, Position = 103)]
    [Category("Charging")]
    bool? IsPaused { get; }

    /// <summary>
    /// Whether the charger can follow commands, or null when unknown, for example while it is offline. A charger that takes no commands at all reports null.
    /// </summary>
    [State(IsDiscrete = true, Position = 105)]
    [Category("Charging")]
    VehicleChargerControlStatus? ControlStatus { get; }

    /// <summary>
    /// The number of phases that the vehicle charges on, or null when unknown.
    /// </summary>
    [State(Position = 332)]
    [Category("Charging")]
    int? ChargingPhases { get; }
}
