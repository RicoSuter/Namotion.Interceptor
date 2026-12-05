namespace Namotion.ZWave.DeviceDatabase;

/// <summary>
/// The severity of a device database comment.
/// </summary>
public enum ZWaveDeviceCommentLevel
{
    /// <summary>Information about the device.</summary>
    Info,

    /// <summary>A known problem with a workaround or limited impact.</summary>
    Warning,

    /// <summary>A known problem that breaks the device or the network.</summary>
    Error
}
