namespace Namotion.ZWave;

/// <summary>How a <see cref="ZWaveNetworkOperation"/> ended, decided from its callbacks and the node list after it.</summary>
public enum ZWaveNetworkOperationOutcome
{
    /// <summary>
    /// Nothing is certain: for example the node list could not be read or does not match the callbacks, a callback is
    /// missing, or the connection ended. The network may have changed, which only a new connection shows.
    /// </summary>
    Unclear,

    /// <summary>The device was added under a new node ID, and its node is in <see cref="ZWaveController.Nodes"/>.</summary>
    Added,

    /// <summary>
    /// The controller reported a node ID that was already in use, so the device is taken as the one already in the network.
    /// Nothing changed.
    /// </summary>
    AlreadyInNetwork,

    /// <summary>The node left the network. <see cref="ZWaveController.Nodes"/> still has it until the next connection.</summary>
    Removed,

    /// <summary>
    /// The controller reset a device, but every node is still in the network: the device belonged to another one, also
    /// when the reported node ID is in use here.
    /// </summary>
    ForeignDeviceReset,

    /// <summary>No device was found, and nothing changed.</summary>
    NoDevice,

    /// <summary>The failed node was not removed, as it answered or the controller could not remove it. Nothing changed.</summary>
    NotRemoved
}
