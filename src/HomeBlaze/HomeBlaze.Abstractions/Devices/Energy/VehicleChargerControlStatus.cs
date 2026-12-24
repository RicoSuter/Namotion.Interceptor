namespace HomeBlaze.Abstractions.Devices.Energy;

/// <summary>
/// Whether an electric vehicle charger can follow the commands of a controller. When several conditions apply, the highest value wins, for example
/// <see cref="Locked"/> over <see cref="SelfControlled"/>.
/// </summary>
/// <remarks>
/// Treat a value that you do not know as not controllable, because values can be added, also between the existing ones.
/// </remarks>
public enum VehicleChargerControlStatus
{
    /// <summary>The charger follows commands.</summary>
    Available = 0,

    /// <summary>
    /// The charger decides itself when or how much it charges, for example with its own solar mode or a schedule, and commands would interfere.
    /// </summary>
    SelfControlled = 100,

    /// <summary>The charger is locked, or waits for an authorization such as an RFID card, and charges only after it was unlocked or authorized.</summary>
    Locked = 200,

    /// <summary>The charger installs an update.</summary>
    Updating = 300,

    /// <summary>The charger has a fault.</summary>
    Error = 400
}
