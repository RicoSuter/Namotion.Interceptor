namespace HomeBlaze.Energy.Control.Notifications;

/// <summary>
/// What an owner can get a message about.
/// </summary>
internal enum IncidentKind
{
    /// <summary>The control cannot run.</summary>
    ControlFailed,

    /// <summary>The surplus is not known.</summary>
    DataMissing,

    /// <summary>A car did not start to charge after a pause.</summary>
    DidNotStart,

    /// <summary>Somebody else has paused a load.</summary>
    Paused,

    /// <summary>The device of a load has refused the commands.</summary>
    Refused,

    /// <summary>The state of a load cannot be saved, so it is left alone.</summary>
    SavingFailed,

    /// <summary>A charger with a car cannot be reached.</summary>
    Unreachable,

    /// <summary>Somebody else has changed the limit of the device of a load.</summary>
    LimitChanged,

    /// <summary>The circuit of a load has no room for more.</summary>
    NoRoom,

    /// <summary>A car was plugged in.</summary>
    PluggedIn,

    /// <summary>A car was unplugged.</summary>
    Unplugged
}
