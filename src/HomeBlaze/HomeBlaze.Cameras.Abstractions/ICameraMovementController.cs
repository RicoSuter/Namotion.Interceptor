using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Cameras.Abstractions;

/// <summary>
/// Controller interface for cameras that can pan, tilt or zoom.
/// </summary>
/// <remarks>
/// Every method throws <see cref="InvalidOperationException"/> when another attempt is of no use before something changes,
/// for example because the camera is not running or cannot move that way. <see cref="GetMovementCapabilitiesAsync"/> can
/// return a <see cref="CameraMovementCapabilities.Hint"/> that says what is missing instead. Any other exception is a failed
/// attempt with a message for the user. When the camera is stopped or its settings change during a call, a new call uses the
/// new settings.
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
    /// camera is dropped by any later call to move or stop it, also by one that is refused because the camera cannot do it.
    /// As an operation, only people can call it, because a camera that turns away no longer watches its place.
    /// </summary>
    /// <param name="pan">The speed to the right, from -1 to 1. Negative is to the left.</param>
    /// <param name="tilt">The speed upwards, from -1 to 1. Negative is downwards.</param>
    /// <param name="zoom">The speed of zooming in, from -1 to 1. Negative is zooming out.</param>
    /// <param name="cancellationToken">
    /// Stops the camera when it is canceled before the call has completed, unless a later call has replaced this one.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">A speed is not between -1 and 1.</exception>
    [Operation(RequiresConfirmation = true)]
    Task MoveAsync(
        [OperationParameter(Unit = StateUnit.Percent)] decimal pan,
        [OperationParameter(Unit = StateUnit.Percent)] decimal tilt,
        [OperationParameter(Unit = StateUnit.Percent)] decimal zoom,
        CancellationToken cancellationToken);

    /// <summary>
    /// Stops the movement. No earlier call of <see cref="MoveAsync"/> moves the camera afterwards. A call that waits for the
    /// camera is dropped by any later call to move or stop it, also by one that is refused because the camera cannot do it. A
    /// movement to a position, see <see cref="ICameraPositionController"/>, does not end by itself, so repeat a stop that failed
    /// or was dropped.
    /// </summary>
    /// <param name="cancellationToken">Ends only the waiting and does not keep the stop from being sent.</param>
    /// <exception cref="InvalidOperationException">
    /// Also when the configuration changes before the stop is sent. The stop is then not sent, and a movement of
    /// <see cref="MoveAsync"/> ends by itself after its 2 seconds. Another call stops any movement at once.
    /// </exception>
    [Operation]
    Task StopMovementAsync(CancellationToken cancellationToken);
}
