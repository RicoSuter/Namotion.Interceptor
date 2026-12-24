using HomeBlaze.Energy.Loads.Vehicles.Levels;

namespace HomeBlaze.Energy.Loads.Vehicles;

/// <summary>
/// What the control has seen at a wallbox itself, without the history. It is kept over a restart.
/// </summary>
internal sealed record FollowedSession
{
    /// <summary>The name of the car that <see cref="State"/> belongs to, or null without one.</summary>
    public string? VehicleName { get; init; }

    /// <summary>The state of the last estimate.</summary>
    public required VehicleLevelState State { get; init; }

    /// <summary>When the car was plugged in, or null while none is.</summary>
    public required DateTimeOffset? PluggedInAt { get; init; }

    /// <summary>When a car was last unplugged, or null when that is not known.</summary>
    public required DateTimeOffset? UnpluggedAt { get; init; }

    /// <summary>Gets the energy in Wh since a time. It must not change anymore, because the simulation reads it as well.</summary>
    public required Func<DateTimeOffset, decimal> GetChargedEnergySince { get; init; }
}
