using System.ComponentModel;

using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Abstractions.Devices.Energy;

/// <summary>
/// The limits of the charging current of an electric vehicle charger: the one that is set, and what the charger can do.
/// </summary>
[SubjectAbstraction]
[Description("Reports on how many phases a vehicle charges and the limits of the charging current.")]
public interface IVehicleChargerLimitState
{
    /// <summary>
    /// The number of phases the vehicle charges on, or null when unknown.
    /// </summary>
    [State(Position = 332)]
    [Category("Charging")]
    int? ChargingPhases { get; }

    /// <summary>
    /// The limit that is set at the charger, as the most current per phase in amperes that a vehicle can draw now. What the charger can do is between
    /// <see cref="MinimumAvailableChargingCurrent"/> and <see cref="MaximumAvailableChargingCurrent"/>.
    /// </summary>
    [State(Unit = StateUnit.Ampere, Position = 333)]
    [Category("Charging")]
    decimal? ChargingCurrentLimit { get; }

    /// <summary>
    /// The most current the installation allows per phase in amperes.
    /// </summary>
    [State(Unit = StateUnit.Ampere, Position = 334)]
    [Category("Charging")]
    decimal? MaximumAvailableChargingCurrent { get; }

    /// <summary>
    /// The lowest current per phase in amperes that the charger can offer a vehicle, or null when unknown. The standard IEC 61851 allows no charger to
    /// offer less than 6 A, and some start higher.
    /// </summary>
    [State(Unit = StateUnit.Ampere, Position = 335)]
    [Category("Charging")]
    decimal? MinimumAvailableChargingCurrent { get; }
}
