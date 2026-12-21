namespace Namotion.Devices.SunSpec.Blocks;

/// <summary>
/// Whether a configured vendor block is read.
/// </summary>
public enum SunSpecBlockState
{
    /// <summary>Not probed yet, or every probe read was answered with a busy, gateway or other transient exception; probed again at the next discovery.</summary>
    Pending,

    /// <summary>Answered at discovery and polled.</summary>
    Active,

    /// <summary>Rejected by the device with a Modbus exception; not read again until its configuration or definition changes or the application restarts.</summary>
    Rejected,

    /// <summary>The device did not answer while reading it; not read again until its configuration or definition changes or the application restarts.</summary>
    NotAnswered,

    /// <summary>Overlaps the SunSpec model chain or is too close to it to be polled separately; not read.</summary>
    Overlapping,

    /// <summary>Answered with a reply that does not fit the request, such as one with the wrong length; not read again until its configuration or definition changes or the application restarts.</summary>
    Malformed
}
