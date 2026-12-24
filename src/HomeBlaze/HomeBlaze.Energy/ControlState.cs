namespace HomeBlaze.Energy;

/// <summary>
/// Whether an energy manager controls the loads now.
/// </summary>
public enum ControlState
{
    /// <summary>The control is switched off, and no device has anything left of it.</summary>
    Off,

    /// <summary>The control is switched off, and devices still get back what their owner has set.</summary>
    GivingBack,

    /// <summary>The control is switched on and waits for devices, or for another manager that still gives them back.</summary>
    Starting,

    /// <summary>The manager controls the loads.</summary>
    Active,

    /// <summary>The manager controls the loads without knowing the surplus, so each load does what its setting for missing data says.</summary>
    DataMissing,

    /// <summary>The control is switched on but cannot run, for example because of an invalid configuration. The devices are given back, after an
    /// unexpected error only when it lasts for 3 minutes.</summary>
    Error
}
