using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Abstractions.Networking;

namespace HomeBlaze.Energy.Loads.Chargers;

/// <summary>
/// What a charger reports at one time. It only has the values that decide about commands.
/// </summary>
internal sealed record ChargerReading
{
    /// <summary>
    /// When the charger was asked for the values, or null when it never was. They can be older.
    /// </summary>
    public required DateTimeOffset? ReadAt { get; init; }

    /// <summary>
    /// Whether the charger was read and is connected. When it is not, the other values can be the last known ones.
    /// </summary>
    public required bool IsConnected { get; init; }

    /// <summary>
    /// Whether a car is plugged in, or null when unknown. A charger that is itself offline always reports null.
    /// </summary>
    public required bool? IsPluggedIn { get; init; }

    public required bool? IsCharging { get; init; }

    public required bool? IsPaused { get; init; }

    public required VehicleChargerControlStatus? ControlStatus { get; init; }

    /// <summary>
    /// Whether the installation leaves no power for the charger, or null when unknown.
    /// </summary>
    public required bool? IsWaitingForPower { get; init; }

    /// <summary>
    /// The configured maximum current per phase in whole A, or null when it is unknown or below the lowest current, which no command can set again.
    /// </summary>
    public required int? MaximumCurrent { get; init; }

    /// <summary>
    /// Why the serial number cannot be read, or null when it can.
    /// </summary>
    public Exception? SerialNumberError { get; init; }

    /// <summary>
    /// What is known about a charger that has not reported anything.
    /// </summary>
    public static ChargerReading Unknown { get; } = new()
    {
        ReadAt = null, IsConnected = false, IsPluggedIn = null, IsCharging = null, IsPaused = null, ControlStatus = null, IsWaitingForPower = null,
        MaximumCurrent = null
    };

    /// <summary>
    /// Whether a charger has answered. A cloud can also answer for one that is offline or does not exist, and then knows nothing about a car.
    /// </summary>
    public bool HasAnswered => ReadAt is not null && IsPluggedIn is not null;

    /// <summary>
    /// Reads a charger. Without its serial number, it can be another one, so then nothing is known about it.
    /// </summary>
    public static ChargerReading Read(IVehicleChargerState charger)
    {
        _ = DeviceIdentity.GetSerialNumber(charger, out var error);
        if (error is not null)
        {
            return Unknown with { SerialNumberError = error };
        }

        var limitState = charger as IVehicleChargerCurrentLimitState;

        // The time first, because the charger can be updated meanwhile. The values are then newer than the time and not older.
        var readAt = charger.LastUpdated;
        return new ChargerReading
        {
            ReadAt = readAt,
            IsConnected = readAt is not null && charger is not IConnectionState { IsConnected: false },
            IsPluggedIn = charger.IsPluggedIn,
            IsCharging = charger.IsCharging,
            IsPaused = charger.IsPaused,
            ControlStatus = charger.ControlStatus,
            IsWaitingForPower = charger.IsWaitingForPower,
            MaximumCurrent = limitState?.ChargingCurrentLimit is { } current && current >= (ChargerLoad.FindMinimumCurrent(limitState) ?? ChargerLoad.StandardMinimumCurrent)
                ? (int)current
                : null
        };
    }

    /// <summary>
    /// Gets the serial number of a charger, or null when it has none. It can be a setting, so it says nothing until <see cref="HasAnswered"/>.
    /// </summary>
    public static string? GetSerialNumber(IVehicleChargerState charger) => DeviceIdentity.GetSerialNumber(charger);
}
