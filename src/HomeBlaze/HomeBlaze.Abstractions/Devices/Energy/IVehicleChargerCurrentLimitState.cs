using System.ComponentModel;

using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Abstractions.Devices.Energy;

/// <summary>
/// The limits of the charging current of an electric vehicle charger: the one that is set, and what the charger can offer.
/// </summary>
[SubjectAbstraction]
[Description("Reports the limit of the charging current that is set, and the lowest and highest current that the charger can offer.")]
public interface IVehicleChargerCurrentLimitState
{
    /// <summary>
    /// The limit that is set at the charger, as the most current per phase in amperes that a vehicle may draw, or null when unknown. The charger can offer
    /// less, for example because of power sharing, its own solar mode or a limit of the installation. While charging is paused, it is the limit that applies
    /// once charging resumes. An implementation states whether the limit outlasts the charging session.
    /// </summary>
    [State(Unit = StateUnit.Ampere, Position = 333)]
    [Category("Charging")]
    decimal? ChargingCurrentLimit { get; }

    /// <summary>
    /// The highest current per phase in amperes that the installation and the charger allow, or null when unknown.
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
