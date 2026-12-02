namespace Namotion.ZWave;

/// <summary>
/// The last completed stage of a node's interview. An interrupted interview continues after it.
/// </summary>
public enum ZWaveInterviewStage
{
    /// <summary>Nothing is known about the node yet.</summary>
    None,

    /// <summary>The protocol info was read from the controller.</summary>
    ProtocolInfo,

    /// <summary>The node sent its node information frame.</summary>
    NodeInfo,

    /// <summary>Manufacturer Specific, the versions, the endpoints and the static part of every command class are known.</summary>
    CommandClasses,

    /// <summary>The device database was searched for the product.</summary>
    DeviceDatabase,

    /// <summary>The interview is complete.</summary>
    Complete
}
