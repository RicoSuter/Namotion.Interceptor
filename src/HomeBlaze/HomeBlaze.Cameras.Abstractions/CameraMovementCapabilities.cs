namespace HomeBlaze.Cameras.Abstractions;

/// <summary>
/// What a camera can move.
/// </summary>
public sealed record CameraMovementCapabilities
{
    /// <summary>
    /// Whether the camera can turn to the sides and up and down.
    /// </summary>
    public bool CanPanAndTilt { get; init; }

    /// <summary>
    /// Whether the camera can zoom.
    /// </summary>
    public bool CanZoom { get; init; }
}
