using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Cameras.Abstractions;

/// <summary>
/// Controller interface for cameras that can move to a position.
/// </summary>
/// <remarks>
/// When the camera is stopped or its settings change during a call, the call throws <see cref="InvalidOperationException"/>, and
/// a new call uses the new settings. A movement that the camera has already accepted goes on.
/// </remarks>
[SubjectAbstraction]
[Description("Moves a camera to a pan, tilt and zoom position.")]
public interface ICameraPositionController
{
    /// <summary>
    /// Moves the camera to a position and returns when the camera has accepted it, which is before it gets there. The call and
    /// the ones of <see cref="ICameraMovementController"/> replace each other: the latest one counts, and any of them that
    /// still waits for the camera is dropped, also when the latest one is refused because the camera cannot do it. The movement
    /// does not end by itself before the camera gets there, so repeat a stop that failed or was dropped. As an operation, only
    /// people can call it, like <see cref="ICameraMovementController.MoveAsync"/>.
    /// </summary>
    /// <param name="pan">The horizontal position from -1 (left end) to 1 (right end), or null to keep it.</param>
    /// <param name="tilt">The vertical position from -1 (lower end) to 1 (upper end), or null to keep it.</param>
    /// <param name="zoom">The zoom position from 0 (all the way out) to 1 (all the way in), or null to keep it.</param>
    /// <param name="cancellationToken">
    /// Stops the camera when it is canceled before the call has completed, unless a later call has replaced this one.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">A position is out of its range.</exception>
    /// <exception cref="ArgumentException">
    /// No position is given, or only one of <paramref name="pan"/> and <paramref name="tilt"/> to a camera that moves both only
    /// together.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Another attempt is of no use before something changes, for example because the camera is not running or cannot move to a
    /// position. Any other exception is a failed attempt with a message for the user.
    /// </exception>
    [Operation(RequiresConfirmation = true)]
    Task MoveToPositionAsync(
        [OperationParameter(Unit = StateUnit.Percent)] decimal? pan,
        [OperationParameter(Unit = StateUnit.Percent)] decimal? tilt,
        [OperationParameter(Unit = StateUnit.Percent)] decimal? zoom,
        CancellationToken cancellationToken);
}
