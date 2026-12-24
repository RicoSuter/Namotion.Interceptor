namespace HomeBlaze.Energy.Blazor.Editing.Devices.Live;

/// <summary>What a reading says about the direction of a meter.</summary>
internal enum DirectionState
{
    /// <summary>Power flows, so the owner can compare the direction.</summary>
    Clear,

    /// <summary>No power flows, so nothing can be seen.</summary>
    Idle,

    /// <summary>The direction cannot be right.</summary>
    Doubtful
}
