namespace HomeBlaze.Abstractions.Devices.Energy;

/// <summary>
/// Whether an electric vehicle charger can follow the commands of a controller. When several conditions apply, the most blocking one wins, for example
/// <see cref="Locked"/> over <see cref="SelfControlled"/>.
/// </summary>
/// <remarks>
/// Treat a value that you do not know as not controllable, because values can be added.
/// </remarks>
public enum VehicleChargerControlStatus
{
    /// <summary>The charger follows commands.</summary>
    Available,

    /// <summary>The charger follows commands, but the installation has no power left for it, for example because other chargers use it.</summary>
    WaitingForPower,

    /// <summary>
    /// The charger decides itself when or how much it charges, for example with its own solar mode or a schedule, and commands would interfere.
    /// </summary>
    SelfControlled,

    /// <summary>The charger is locked, or waits for an authorization such as an RFID card, and charges only after it was unlocked or authorized.</summary>
    Locked,

    /// <summary>The charger installs an update.</summary>
    Updating,

    /// <summary>The charger has a fault.</summary>
    Error
}
