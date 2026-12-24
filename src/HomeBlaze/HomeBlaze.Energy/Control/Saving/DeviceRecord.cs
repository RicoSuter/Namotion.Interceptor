using System.Text.Json.Serialization;
using HomeBlaze.Energy.Loads;

namespace HomeBlaze.Energy.Control.Saving;

/// <summary>
/// What is saved about one device in a file of its own. It belongs to the serial number of the device, and to its path only when it reports none.
/// </summary>
internal abstract record DeviceRecord
{
    /// <summary>The canonical path of the device, the last known one when it has a serial number. Empty when only the number is known.</summary>
    public required string DevicePath { get; init; }

    /// <summary>The type of the device, because the numbers of two makers can be the same. Null when unknown.</summary>
    public string? DeviceKind { get; init; }

    /// <summary>The serial number of the device, or null when it has never reported one.</summary>
    public string? SerialNumber { get; init; }

    /// <summary>The number of the write, by which the latest of several files of the same device is found after a crash.</summary>
    public long Revision { get; init; }

    /// <summary>The key of the device, see <see cref="DeviceIdentity.GetKey(string?, string?, string)"/>.</summary>
    [JsonIgnore]
    public string Key => DeviceIdentity.GetKey(DeviceKind, SerialNumber, DevicePath);
}
