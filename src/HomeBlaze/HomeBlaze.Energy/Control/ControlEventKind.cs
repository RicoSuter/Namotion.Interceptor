namespace HomeBlaze.Energy.Control;

/// <summary>
/// What has happened while an energy manager controls loads.
/// </summary>
internal enum ControlEventKind
{
    /// <summary>The control cannot run because of an error, so the devices are given back.</summary>
    ControlFailed,

    /// <summary>The surplus is not known, and the loads do what their setting for missing data says.</summary>
    DataMissing,

    /// <summary>The surplus is known again.</summary>
    DataComplete,

    /// <summary>A car was plugged in.</summary>
    PluggedIn,

    /// <summary>A car was unplugged.</summary>
    Unplugged,

    /// <summary>A device draws no power after it was switched on again. It stays on for the rest of the session.</summary>
    DidNotStart,

    /// <summary>Somebody else has switched off a device, and it is left to its owner.</summary>
    SwitchedOffByOthers,

    /// <summary>Somebody else has changed the limit of a device.</summary>
    LimitChangedByOthers,

    /// <summary>A device has refused several commands, so it is given back for a while.</summary>
    CommandsRefused,

    /// <summary>The state of a device cannot be saved, so it is not controlled until this is possible again.</summary>
    SavingFailed
}
