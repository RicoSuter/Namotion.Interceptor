using HomeBlaze.Abstractions.Devices.Energy;
using Namotion.Devices.Wallbox.Model;

namespace Namotion.Devices.Wallbox;

/// <summary>
/// Maps a status of the cloud to the values that a charger shows.
/// </summary>
internal static class WallboxStatusMapper
{
    /// <summary>
    /// Maps a status, or null for no status, as before the first one: every value is then unknown and the charger is not connected.
    /// </summary>
    public static WallboxStatusValues Map(ChargerStatusResponse? status)
    {
        var chargerStatus = status?.Status ?? WallboxChargerStatus.Unknown;

        // Disconnected means the charger itself has no connection to the cloud (power or network loss);
        // a charger without a car reports Ready. The other values are then the last ones it sent.
        var isConnected = status is not null && chargerStatus is not WallboxChargerStatus.Disconnected;

        bool? isLocked = status?.ConfigData?.Locked switch
        {
            1 => true,
            0 => false,
            _ => null
        };
        var isEcoSmartEnabled = status?.ConfigData?.Ecosmart?.IsEnabled;

        var isPluggedIn = isConnected ? MapIsPluggedIn(chargerStatus) : null;
        var isCharging = isConnected ? chargerStatus is WallboxChargerStatus.Charging or WallboxChargerStatus.Discharging : (bool?)null;

        return new WallboxStatusValues
        {
            IsConnected = isConnected,
            StatusMessage = chargerStatus is WallboxChargerStatus.Disconnected ? "Charger is offline" : null,
            ChargerStatus = chargerStatus,
            IsLocked = isLocked,
            IsEcoSmartEnabled = isEcoSmartEnabled,
            IsPluggedIn = isPluggedIn,
            IsCharging = isCharging,
            ChargingPower = status?.ChargingPowerInKw * 1000m,

            // Workaround: Pulsar MAX firmware always returns charging_speed=0.
            ChargingCurrent = status is null
                ? null
                : status.ChargingCurrent > 0
                    ? status.ChargingCurrent
                    : status is { CurrentMode: { } phases and > 0, ChargingPowerInKw: { } powerInKw and > 0 }
                        ? Math.Round(powerInKw * 1000m / (230m * phases), 1)
                        : 0,

            // max_available_power from the API is actually the hardware max current in amps
            MaximumChargingCurrentLimit = status?.MaxAvailablePower > 0 ? status.MaxAvailablePower : null,
            ChargingCurrentLimit = status?.ConfigData?.MaximumChargingCurrent,
            MaximumChargingPower = status is { MaxAvailablePower: { } maximumCurrent and > 0, CurrentMode: { } currentPhases and > 0 }
                ? maximumCurrent * 230m * currentPhases
                : null,

            SessionChargeLevel = status?.StateOfCharge / 100m,
            SessionAddedEnergy = status?.AddedEnergy * 1000m,
            SessionAddedGreenEnergy = status?.AddedGreenEnergy * 1000m,
            SessionAddedGridEnergy = status?.AddedGridEnergy * 1000m,
            SessionAddedRange = status?.AddedRange,
            SessionChargingTime = status?.ChargingTime is { } chargingSeconds ? TimeSpan.FromSeconds(chargingSeconds) : null,
            SessionCost = status is { AddedEnergy: > 0, Cost: 0 } ? null : status?.Cost,
            IsSessionFinished = status?.IsFinished == true,

            EnergyPrice = status?.ConfigData?.EnergyPrice,
            Currency = status?.ConfigData?.Currency?.Symbol,
            EcoSmartMode = status?.ConfigData?.Ecosmart is { } eco
                ? eco.IsEnabled ? (WallboxEcoSmartMode)eco.Mode : WallboxEcoSmartMode.Disabled
                : null,

            ProductCode = status?.ConfigData?.PartNumber,
            Model = MapPartNumberToModel(status?.ConfigData?.PartNumber),
            SoftwareVersion = status?.ConfigData?.Software?.CurrentVersion,
            AvailableSoftwareUpdate = status?.ConfigData?.Software?.IsUpdateAvailable == true ? status.ConfigData.Software.LatestVersion : null,

            CombinedStates = MapCombinedStates(isConnected, chargerStatus, isLocked, isEcoSmartEnabled, isPluggedIn, isCharging)
        };
    }

    // As IEC 61851 reads it from the control pilot: status_id is the state of the firmware in decimal, whose high nibble follows the groups
    // of the pilot (A no vehicle, B vehicle connected, C charging), and D is the own group of Wallbox for a locked charger. The exception is
    // 164 (0xA4, Finish, mapped to Waiting): in group A, but the session ended with the vehicle still connected, so it maps to true.
    private static bool? MapIsPluggedIn(WallboxChargerStatus status) => status switch
    {
        WallboxChargerStatus.Ready or WallboxChargerStatus.Locked => false,
        WallboxChargerStatus.Waiting or WallboxChargerStatus.Scheduled or WallboxChargerStatus.Paused or WallboxChargerStatus.WaitingForCarDemand
            or WallboxChargerStatus.WaitingInQueueByPowerSharing or WallboxChargerStatus.WaitingInQueueByPowerBoost
            or WallboxChargerStatus.WaitingMidFailed or WallboxChargerStatus.WaitingMidSafetyMarginExceeded
            or WallboxChargerStatus.WaitingInQueueByEcoSmart or WallboxChargerStatus.Charging or WallboxChargerStatus.Discharging
            or WallboxChargerStatus.LockedCarConnected => true,

        // Error, Updating, Disconnected, Unknown and any status added later.
        _ => null
    };

    /// <summary>
    /// Maps the values that the combined states depend on.
    /// </summary>
    public static WallboxCombinedStates MapCombinedStates(
        bool isConnected, WallboxChargerStatus status, bool? isLocked, bool? isEcoSmartEnabled, bool? isPluggedIn, bool? isCharging) => new()
    {
        IsPaused = !isConnected ? null : status switch
        {
            WallboxChargerStatus.Paused => true,

            // These hide whether charging is also paused.
            WallboxChargerStatus.Unknown or WallboxChargerStatus.Disconnected or WallboxChargerStatus.Error or WallboxChargerStatus.Updating
                or WallboxChargerStatus.Locked or WallboxChargerStatus.LockedCarConnected => null,
            _ => false
        },

        // From the most to the least blocking condition.
        ControlStatus = !isConnected ? null : status switch
        {
            WallboxChargerStatus.Unknown or WallboxChargerStatus.Disconnected => null,

            // Without its energy meter (MID) the charger does not charge.
            WallboxChargerStatus.Error or WallboxChargerStatus.WaitingMidFailed or WallboxChargerStatus.WaitingMidSafetyMarginExceeded =>
                VehicleChargerControlStatus.Error,
            WallboxChargerStatus.Updating => VehicleChargerControlStatus.Updating,
            WallboxChargerStatus.Locked or WallboxChargerStatus.LockedCarConnected => VehicleChargerControlStatus.Locked,
            _ when isLocked == true => VehicleChargerControlStatus.Locked,
            WallboxChargerStatus.Scheduled or WallboxChargerStatus.WaitingInQueueByEcoSmart => VehicleChargerControlStatus.SelfControlled,
            _ when isEcoSmartEnabled == true => VehicleChargerControlStatus.SelfControlled,
            _ => VehicleChargerControlStatus.Available
        },

        IsWaitingForPower = !isConnected ? null : status switch
        {
            WallboxChargerStatus.Unknown => null,
            WallboxChargerStatus.WaitingInQueueByPowerSharing or WallboxChargerStatus.WaitingInQueueByPowerBoost => true,
            _ => false
        },

        IconColor = isCharging == true ? "Success" : isPluggedIn == true ? "Warning" : null,
        IsLockEnabled = isConnected && isLocked != true,
        IsUnlockEnabled = isConnected && isLocked == true,
        IsPauseChargingEnabled = isConnected && isCharging == true,
        IsResumeChargingEnabled = isConnected && status == WallboxChargerStatus.Paused
    };

    /// <summary>
    /// Maps a part number to the name of the model, or returns the part number for an unknown model.
    /// </summary>
    public static string? MapPartNumberToModel(string? partNumber)
    {
        if (string.IsNullOrEmpty(partNumber))
            return null;

        if (partNumber.Length < 3)
            return partNumber;

        return partNumber[..3] switch
        {
            "PLP" => "Pulsar MAX",
            "PLM" => "Pulsar MAX",
            "PLS" => "Pulsar Plus",
            "CPB" => "Commander 2",
            "CPC" => "Commander 2",
            "QSA" => "Quasar",
            "QSB" => "Quasar 2",
            "SPB" => "Supernova",
            "CMX" => "Copper SB",
            _ => partNumber
        };
    }
}
