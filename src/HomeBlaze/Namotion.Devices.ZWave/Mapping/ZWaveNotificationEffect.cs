using HomeBlaze.Abstractions.Sensors;

namespace Namotion.Devices.ZWave.Mapping;

/// <summary>
/// The states a notification, sensor alarm or binary sensor report sets; a null member leaves its state unchanged.
/// </summary>
internal readonly record struct ZWaveNotificationEffect(
    bool? IsSmokeDetected = null,
    bool? IsCarbonMonoxideDetected = null,
    bool? IsLeakDetected = null,
    DoorState? DoorState = null,
    bool? IsPresent = null,
    bool? IsTampered = null)
{
    /// <summary>Gets whether the report sets no state.</summary>
    public bool IsEmpty => this == default;
}
