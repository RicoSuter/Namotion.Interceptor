using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Devices.Vehicles;
using HomeBlaze.Energy.Loads.Vehicles.Levels;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;

namespace HomeBlaze.Energy.Loads.Vehicles;

/// <summary>
/// Reads what a car reports now.
/// </summary>
public static class LiveVehicle
{
    /// <summary>
    /// The names of the properties of a car that history must record.
    /// </summary>
    public static IReadOnlyList<string> RecordedProperties { get; } =
    [
        nameof(IVehicleChargingState.BatteryLevel),
        nameof(IVehicleChargingState.ChargeLimit),
        nameof(IVehicleChargingState.IsPluggedIn),
        nameof(IVehicleChargingState.IsCharging)
    ];

    /// <summary>
    /// Reads the latest charge level with the time at which the car measured it, as <see cref="IVehicleChargingState"/> describes it.
    /// </summary>
    /// <param name="vehicle">The car.</param>
    /// <returns>The level from 0 to 1 and its time, or null when the car reports no such level or no time is known.</returns>
    public static (decimal Level, DateTimeOffset MeasuredAt)? ReadLevel(IVehicleChargingState vehicle) =>
        Read(vehicle) is { } reading ? (reading.Level, reading.MeasuredAt) : null;

    internal static VehicleReading? Read(IVehicleChargingState vehicle)
    {
        // First, because the car writes it after the values that it describes. An old level would otherwise get a new time.
        var updatedAt = (vehicle as ILastUpdatedProvider)?.LastUpdated;
        var writtenAt = (vehicle as IInterceptorSubject)?.TryGetRegisteredProperty(nameof(vehicle.BatteryLevel))?.Reference.TryGetWriteTimestamp();
        var plugChangedAt = (vehicle as IInterceptorSubject)?.TryGetRegisteredProperty(nameof(vehicle.IsPluggedIn))?.Reference.TryGetWriteTimestamp();
        if (GetShare(vehicle.BatteryLevel) is not { } level)
        {
            return null;
        }

        if (updatedAt is null || writtenAt > updatedAt)
        {
            return writtenAt is { } time ? new VehicleReading(level, time) : null;
        }

        // The plug has no time of its own, so it only counts with the one of the whole report.
        return new VehicleReading(level, updatedAt.Value, vehicle.IsPluggedIn, plugChangedAt);
    }

    /// <summary>
    /// Reads the level from 0 to 1 at which the car stops charging, or null when it reports no such level.
    /// </summary>
    internal static decimal? ReadChargeLimit(IVehicleChargingState vehicle) => GetShare(vehicle.ChargeLimit);

    private static decimal? GetShare(decimal? value) => value is >= 0m and <= 1m ? value : null;
}
