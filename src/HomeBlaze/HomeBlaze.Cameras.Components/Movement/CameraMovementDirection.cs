using System.Text.Json.Serialization;

namespace HomeBlaze.Cameras.Components.Movement;

/// <summary>
/// Where a button of the <see cref="CameraMovementControls"/> moves the camera.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<CameraMovementDirection>))]
public enum CameraMovementDirection
{
    Left,
    Right,
    Up,
    Down,

    /// <summary>Zooms in.</summary>
    In,

    /// <summary>Zooms out.</summary>
    Out
}
