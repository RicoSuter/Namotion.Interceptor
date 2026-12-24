using System.ComponentModel;

using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Abstractions.Devices.Energy;

/// <summary>
/// The limit of the charging current of an electric vehicle charger that is set, and the range in which <see cref="IVehicleChargerCurrentLimitController.SetChargingCurrentLimitAsync"/> sets it.
/// </summary>
[SubjectAbstraction]
[Description("Reports the limit of the charging current that is set, and the lowest and highest limit that can be set.")]
public interface IVehicleChargerCurrentLimitState
{
    /// <summary>
    /// The lowest current in amperes per phase that a charger may offer a vehicle.
    /// </summary>
    const decimal LowestChargingCurrentLimit = 6m;

    /// <summary>
    /// The limit that is set at the charger, as the most current per phase in amperes that a vehicle may draw, or null when unknown. The charger can offer
    /// less, for example because of power sharing, its own solar mode or a limit of the installation. While charging is paused, it is the limit that applies
    /// once charging resumes. An implementation states whether the limit outlasts the charging session.
    /// </summary>
    [State(Unit = StateUnit.Ampere, Position = 333)]
    [Category("Charging")]
    decimal? ChargingCurrentLimit { get; }

    /// <summary>
    /// The highest limit in amperes per phase that <see cref="IVehicleChargerCurrentLimitController.SetChargingCurrentLimitAsync"/> accepts, the highest
    /// current that the installation and the charger allow. Null when unknown, and then
    /// <see cref="IVehicleChargerCurrentLimitController.SetChargingCurrentLimitAsync"/> may refuse any current with <see cref="ArgumentOutOfRangeException"/>. A known bound may stay while the charger is offline.
    /// </summary>
    [State(Unit = StateUnit.Ampere, Position = 334)]
    [Category("Charging")]
    decimal? MaximumChargingCurrentLimit { get; }

    /// <summary>
    /// The lowest limit in amperes per phase that <see cref="IVehicleChargerCurrentLimitController.SetChargingCurrentLimitAsync"/> accepts, the lowest
    /// current that the charger can offer a vehicle, at least <see cref="LowestChargingCurrentLimit"/>. Null when unknown, and then
    /// <see cref="IVehicleChargerCurrentLimitController.SetChargingCurrentLimitAsync"/> may refuse any current with <see cref="ArgumentOutOfRangeException"/>. A known bound may stay while the charger is offline.
    /// </summary>
    [State(Unit = StateUnit.Ampere, Position = 335)]
    [Category("Charging")]
    decimal? MinimumChargingCurrentLimit { get; }
}
