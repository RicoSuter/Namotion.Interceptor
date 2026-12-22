using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;

namespace HomeBlaze.Abstractions.Devices.Energy;

/// <summary>
/// State interface for electric vehicle chargers.
/// </summary>
/// <remarks>
/// The <see cref="ILastUpdatedProvider.LastUpdated"/> of a charger, which every charger state has, also one that takes no commands, is no later than the
/// time at which the shown state was valid. It is written after the values and cleared before them, so read it first.
/// </remarks>
[SubjectAbstraction]
[Description("Electric vehicle charger state with charge level, power and phases, and whether charging is paused and the charger can follow commands.")]
public interface IVehicleChargerState : IChargingState, ILastUpdatedProvider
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
    /// The number of phases that the vehicle charges on, 1, 2 or 3, or null while the vehicle does not charge or when unknown.
    /// </summary>
    [State(Position = 332)]
    [Category("Charging")]
    int? ChargingPhases { get; }
}
