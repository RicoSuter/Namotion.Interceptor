using HomeBlaze.Abstractions.Sensors;

namespace Namotion.Devices.ZWave.Mapping;

/// <summary>
/// The states a notification, sensor alarm or binary sensor report sets; a null state stays unchanged.
/// </summary>
internal readonly record struct ZWaveNotificationEffect(
    bool? IsSmokeDetected = null,
    bool? IsCarbonMonoxideDetected = null,
    bool? IsLeakDetected = null,
    DoorState? DoorState = null,
    bool? IsPresent = null,
    bool? IsTampered = null)
{
    /// <summary>
    /// Gets whether the report does not say which of its states the device has, so that it must create no component: an
    /// idle for the whole Home Security type clears presence and tampering, and a device may detect only one of them.
    /// </summary>
    public bool IsAmbiguous { get; init; }

    /// <summary>Gets whether the report sets no state.</summary>
    public bool IsEmpty => this == default;
}
