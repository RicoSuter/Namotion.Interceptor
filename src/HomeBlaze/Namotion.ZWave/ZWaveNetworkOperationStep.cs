namespace Namotion.ZWave;

/// <summary>Where a <see cref="ZWaveNetworkOperation"/> stands.</summary>
public enum ZWaveNetworkOperationStep
{
    /// <summary>The checks run, or the controller has not reported that it is ready.</summary>
    Starting,

    /// <summary>The window is open: the controller waits for a device.</summary>
    WaitingForDevice,

    /// <summary>The controller found a device and talks to it, so the window is closed.</summary>
    DeviceFound,

    /// <summary>
    /// The controller finishes with the device, or it was told to stop and did not answer yet, see
    /// <see cref="ZWaveNetworkOperation.IsDeviceFound"/>.
    /// </summary>
    Finishing,

    /// <summary>The last STOP is sent, so that the controller waits for no other device.</summary>
    CleaningUp,

    /// <summary>The controller's node list is read, which decides the outcome, and an added node is set up.</summary>
    CheckingNodes,

    /// <summary>The operation ended, see <see cref="ZWaveNetworkOperation.Completion"/>.</summary>
    Completed
}
