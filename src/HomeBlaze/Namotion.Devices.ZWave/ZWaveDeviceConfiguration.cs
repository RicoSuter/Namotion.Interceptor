using HomeBlaze.Abstractions.Attributes;

namespace Namotion.Devices.ZWave;

/// <summary>
/// The configuration of one device of a <see cref="ZWaveHub"/>, stored in the hub's configuration under its node ID.
/// It applies only while the stick belongs to the configured network (<see cref="ZWaveHub.HomeId"/>).
/// </summary>
public sealed record ZWaveDeviceConfiguration
{
    /// <summary>Gets the name shown as the device's title instead of its model, or null for the model.</summary>
    [Configuration]
    public string? Name { get; init; }

    /// <summary>Gets whether the device gets no subject and the hub sends its node nothing.</summary>
    [Configuration]
    public bool IsHidden { get; init; }

    internal bool IsEmpty => Name is null && !IsHidden;
}
