namespace HomeBlaze.Energy.Control.Ownership;

/// <summary>
/// What a manager does with a device that was steered and that it does not control now.
/// </summary>
internal enum HandBackDecision
{
    /// <summary>Nothing, because another manager is responsible for the device or can still come back.</summary>
    LeaveAlone,

    /// <summary>It gives the device back.</summary>
    GiveBack,

    /// <summary>The device stays off, because its owner has chosen mode Off.</summary>
    KeepOff
}
