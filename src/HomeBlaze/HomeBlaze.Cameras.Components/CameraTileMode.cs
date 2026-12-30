namespace HomeBlaze.Cameras.Components;

/// <summary>
/// What a <see cref="CameraTile"/> shows.
/// </summary>
public enum CameraTileMode
{
    /// <summary>The last picture, which is replaced by a new one after <see cref="CameraTile.Interval"/>.</summary>
    Snapshot,

    /// <summary>Live video in low resolution.</summary>
    Live
}
