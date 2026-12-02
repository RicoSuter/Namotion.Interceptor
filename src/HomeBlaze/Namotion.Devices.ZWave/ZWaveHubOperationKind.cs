namespace Namotion.Devices.ZWave;

/// <summary>What a <see cref="ZWaveHub"/> does with the devices of its network.</summary>
public enum ZWaveHubOperationKind
{
    /// <summary>No device is added or removed.</summary>
    None,

    /// <summary>A device is added.</summary>
    AddingDevice,

    /// <summary>A device is removed.</summary>
    RemovingDevice,

    /// <summary>A failed device is removed.</summary>
    RemovingFailedDevice
}
