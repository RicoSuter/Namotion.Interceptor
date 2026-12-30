namespace HomeBlaze.Cameras.Abstractions;

/// <summary>
/// What a camera can move.
/// </summary>
public sealed record CameraMovementCapabilities
{
    /// <summary>
    /// Whether the camera can turn to the left and right.
    /// </summary>
    public bool CanPan { get; init; }

    /// <summary>
    /// Whether the camera can turn up and down.
    /// </summary>
    public bool CanTilt { get; init; }

    /// <summary>
    /// Whether the camera can zoom.
    /// </summary>
    public bool CanZoom { get; init; }
}
