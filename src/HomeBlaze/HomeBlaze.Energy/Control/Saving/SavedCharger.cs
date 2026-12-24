using HomeBlaze.Energy.Loads.Vehicles;
using HomeBlaze.Energy.Loads.Vehicles.Levels;

namespace HomeBlaze.Energy.Control.Saving;

/// <summary>
/// What is known about a charger and the charge level of its car, kept over a restart.
/// </summary>
internal sealed record SavedCharger : DeviceRecord
{
    /// <summary>When the charger has answered to its serial number for the first time.</summary>
    public DateTimeOffset? KnownSince { get; init; }

    /// <summary>Whether another known charger was missing when this one became known, so that its number can be the mistyped one of that charger.</summary>
    public bool IsReplacement { get; init; }

    /// <summary>Since when the charger is left alone, because its number was not known before, or null when it can be controlled.</summary>
    public DateTimeOffset? WaitingSince { get; init; }

    /// <summary>When it was followed last, at most some minutes too early and about one while it is left alone.</summary>
    public DateTimeOffset? FollowedAt { get; init; }

    /// <summary>The name of the car that <see cref="State"/> belongs to.</summary>
    public string? VehicleName { get; init; }

    /// <summary>The state of the estimate.</summary>
    public VehicleLevelState? State { get; init; }

    /// <summary>When the car was plugged in, or null while none is.</summary>
    public DateTimeOffset? PluggedInAt { get; init; }

    /// <summary>When a car was last unplugged, or null when that is not known.</summary>
    public DateTimeOffset? UnpluggedAt { get; init; }

    /// <summary>The most in W that the car could draw, which still counts on its cable while the charger cannot be reached after a restart.</summary>
    public decimal PossiblePower { get; init; }

    /// <summary>The energy in Wh that the charger had delivered at some times, with the latest one last.</summary>
    public EnergyPoint[] Energy { get => field ?? []; init; }
}
