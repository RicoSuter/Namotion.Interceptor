namespace HomeBlaze.Energy.Loads;

/// <summary>
/// What the energy manager does with a device now.
/// </summary>
public enum LoadControlState
{
    /// <summary>The device runs by itself, and nothing of the energy manager is left at it.</summary>
    NotControlled,

    /// <summary>The device is about to be steered, but no command was sent yet, for example because its settings must be known first.</summary>
    TakingOver,

    /// <summary>The device follows the setpoints of the energy manager.</summary>
    Steering,

    /// <summary>The device gets back what its owner has set. It stays so until the device has shown it.</summary>
    GivingBack,

    /// <summary>The energy manager cannot control the device now or not anymore, but it stays off because the mode of the load is Off.</summary>
    KeptOff,

    /// <summary>The energy manager leaves the device alone, because somebody else has switched it off.</summary>
    LeftToOwner,

    /// <summary>The energy manager leaves the device alone for a while, because it has refused several commands.</summary>
    Refused
}
