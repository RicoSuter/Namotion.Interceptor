using Namotion.Devices.Wallbox.Model;

namespace Namotion.Devices.Wallbox;

/// <summary>
/// The values that a charger shows for a status of the cloud, or for no status.
/// </summary>
internal sealed record WallboxStatusValues
{
    public required bool IsConnected { get; init; }

    public required string? StatusMessage { get; init; }

    public required WallboxChargerStatus ChargerStatus { get; init; }

    public required bool? IsLocked { get; init; }

    public required bool? IsEcoSmartEnabled { get; init; }

    public required bool? IsPluggedIn { get; init; }

    public required bool? IsCharging { get; init; }

    public required decimal? ChargingPower { get; init; }

    public required decimal? ChargingCurrent { get; init; }

    public required decimal? MaximumChargingCurrentLimit { get; init; }

    public required decimal? ChargingCurrentLimit { get; init; }

    public required decimal? MaximumChargingPower { get; init; }

    public required decimal? SessionChargeLevel { get; init; }

    public required decimal? SessionAddedEnergy { get; init; }

    public required decimal? SessionAddedGreenEnergy { get; init; }

    public required decimal? SessionAddedGridEnergy { get; init; }

    public required decimal? SessionAddedRange { get; init; }

    public required TimeSpan? SessionChargingTime { get; init; }

    public required decimal? SessionCost { get; init; }

    public required bool IsSessionFinished { get; init; }

    public required decimal? EnergyPrice { get; init; }

    public required string? Currency { get; init; }

    public required WallboxEcoSmartMode? EcoSmartMode { get; init; }

    public required string? ProductCode { get; init; }

    public required string? Model { get; init; }

    public required string? SoftwareVersion { get; init; }

    public required string? AvailableSoftwareUpdate { get; init; }

    public required WallboxCombinedStates CombinedStates { get; init; }
}
