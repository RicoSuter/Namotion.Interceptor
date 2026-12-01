namespace Namotion.ZWave;

/// <summary>Whether nodes can be added and removed, see <see cref="ZWaveController.NetworkManagementState"/>.</summary>
public enum ZWaveNetworkManagementState
{
    /// <summary>
    /// <see cref="ZWaveControllerOptions.StopNetworkManagementOnConnect"/> is off, or the controller supports none of the
    /// operations.
    /// </summary>
    Unavailable,

    /// <summary>An operation can be started.</summary>
    Ready,

    /// <summary>An operation runs.</summary>
    Running,

    /// <summary>
    /// The controller did not confirm that it got the last STOP, so it may still wait for a device. Only a later connection
    /// whose STOP is confirmed leaves this state; everything else works normally.
    /// </summary>
    Blocked
}
