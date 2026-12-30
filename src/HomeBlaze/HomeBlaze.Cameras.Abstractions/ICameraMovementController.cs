using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Cameras.Abstractions;

/// <summary>
/// Controller interface for cameras that can pan, tilt or zoom.
/// </summary>
/// <remarks>
/// Every method throws <see cref="InvalidOperationException"/> when another attempt is of no use before something changes,
/// for example because the camera is not running or cannot move that way. Any other exception is a failed attempt with a
/// message for the user.
/// </remarks>
[SubjectAbstraction]
[Description("Pans, tilts and zooms a camera.")]
public interface ICameraMovementController
{
    /// <summary>
    /// Gets what the camera can move. The camera is asked only once, but again after an attempt that failed.
    /// </summary>
    Task<CameraMovementCapabilities> GetMovementCapabilitiesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Moves the camera at the given speeds, which replace the ones of an earlier call. The movement ends by itself after
    /// 2 seconds, so repeat the call about every second for as long as the camera should move. A call that waits for the
    /// camera is dropped when a later one moves or stops it.
    /// </summary>
    /// <param name="pan">The speed to the right, from -1 to 1. Negative is to the left.</param>
    /// <param name="tilt">The speed upwards, from -1 to 1. Negative is downwards.</param>
    /// <param name="zoom">The speed of zooming in, from -1 to 1. Negative is zooming out.</param>
    /// <param name="cancellationToken">Stops the camera when it is canceled before the call has completed.</param>
    /// <exception cref="ArgumentOutOfRangeException">A speed is not between -1 and 1.</exception>
    [Operation]
    Task MoveAsync(
        [OperationParameter(Unit = StateUnit.Percent)] double pan,
        [OperationParameter(Unit = StateUnit.Percent)] double tilt,
        [OperationParameter(Unit = StateUnit.Percent)] double zoom,
        CancellationToken cancellationToken);

    /// <summary>
    /// Stops the movement. No earlier call of <see cref="MoveAsync"/> moves the camera afterwards.
    /// </summary>
    /// <param name="cancellationToken">Ends only the waiting. The camera is stopped in any case.</param>
    [Operation]
    Task StopMovementAsync(CancellationToken cancellationToken);
}
