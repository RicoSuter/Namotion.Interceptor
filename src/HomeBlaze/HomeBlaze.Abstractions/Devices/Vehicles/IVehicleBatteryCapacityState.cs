using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Abstractions.Devices.Vehicles;

/// <summary>
/// The size of the battery of a vehicle, for vehicles that can tell or estimate it. Implemented by the subject that implements
/// <see cref="IVehicleChargingState"/>.
/// </summary>
[SubjectAbstraction]
[Description("Estimates the usable capacity of the battery of a vehicle.")]
public interface IVehicleBatteryCapacityState
{
    /// <summary>
    /// The usable energy in Wh of the full battery, or null while nothing is known about it. An estimate can be some percent off.
    /// </summary>
    [State(Unit = StateUnit.WattHour, IsEstimated = true, Position = 345)]
    [Category("Charging")]
    decimal? EstimatedBatteryCapacity { get; }
}
