namespace Namotion.Devices.Shelly.Scripts;

/// <summary>
/// The state of a script that HomeBlaze manages on a Shelly device.
/// </summary>
public enum ShellyScriptState
{
    /// <summary>Not synchronized on the current connection yet.</summary>
    Pending,

    /// <summary>The script runs.</summary>
    Running,

    /// <summary>The script exists but does not run.</summary>
    Stopped,

    /// <summary>The synchronization failed or the script disappeared; see the status message.</summary>
    Failed,

    /// <summary>The device cannot run this script.</summary>
    Unsupported
}
