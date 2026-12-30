using HomeBlaze.Abstractions.Devices.Energy;

namespace Namotion.Devices.Wallbox;

/// <summary>
/// The states of a charger that combine several values of a status, and which operations are enabled.
/// </summary>
internal sealed record WallboxCombinedStates
{
    public required bool? IsPaused { get; init; }

    public required VehicleChargerControlStatus? ControlStatus { get; init; }

    public required bool? IsWaitingForPower { get; init; }

    public required string? IconColor { get; init; }

    public required bool IsLockEnabled { get; init; }

    public required bool IsUnlockEnabled { get; init; }

    public required bool IsPauseChargingEnabled { get; init; }

    public required bool IsResumeChargingEnabled { get; init; }
}
