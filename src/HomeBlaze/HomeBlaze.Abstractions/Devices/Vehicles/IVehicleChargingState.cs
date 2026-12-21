using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Devices.Energy;

namespace HomeBlaze.Abstractions.Devices.Vehicles;

/// <summary>
/// Charging state of a vehicle, the end of the cable that is charged, with the battery level and the range.
/// </summary>
/// <remarks>
/// The write timestamp of <c>BatteryLevel</c> is the time at which the vehicle first measured the current level. A later reading with the same level does not change it, and a reading without a measurement time does not write the level.
/// An implementation that receives the measurement time of its readings also implements <see cref="ILastUpdatedProvider"/>. Its <c>LastUpdated</c> is the measurement time of the
/// latest reading with a measurement time that carried the level and <c>IsPluggedIn</c>, also when the level has not changed. It is written after both, so read it first. A reading without a measurement time
/// does not change it, but can change <c>IsPluggedIn</c>. The latest measurement of the level is at the later of <c>LastUpdated</c> and the write timestamp of <c>BatteryLevel</c>.
/// </remarks>
[SubjectAbstraction]
[Description("Reports the charging state of a vehicle: plug, charging, power, battery level, charge limit, remaining time and range.")]
public interface IVehicleChargingState : IChargingState, IBatteryState
{
    /// <summary>
    /// The battery level at which charging stops (0..1).
    /// </summary>
    [State(Unit = StateUnit.Percent, Position = 341)]
    [Category("Charging")]
    decimal? ChargeLimit { get; }

    /// <summary>
    /// The time until the charge limit is reached, or null when the vehicle does not charge.
    /// </summary>
    [State(Position = 342)]
    [Category("Charging")]
    TimeSpan? RemainingChargingTime { get; }

    /// <summary>
    /// The estimated distance the vehicle can still drive, in kilometers.
    /// </summary>
    [State(Unit = StateUnit.Kilometer, Position = 343)]
    [Category("Charging")]
    decimal? Range { get; }
}
