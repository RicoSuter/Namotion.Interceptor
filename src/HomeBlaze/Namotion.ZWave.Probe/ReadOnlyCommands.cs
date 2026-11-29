using System.Collections.Frozen;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Probe;

/// <summary>
/// The commands the interview and the refresh of the current values send with <c>SetWakeUpDestination</c> off, Wake Up No
/// More Information and the Supervision Report; an explicit list, as a name ending in "Get" is no proof that a command only
/// reads, such as Firmware Update Meta Data Request Get.
/// </summary>
internal static class ReadOnlyCommands
{
    private static readonly FrozenSet<Type> Commands =
    [
        typeof(ManufacturerSpecificGet),
        typeof(VersionGet),
        typeof(VersionCommandClassGet),
        typeof(MultiChannelEndPointGet),
        typeof(MultiChannelCapabilityGet),
        typeof(MultiChannelMultiInstanceGet),
        typeof(WakeUpIntervalCapabilitiesGet),
        typeof(WakeUpIntervalGet),
        typeof(SwitchBinaryGet),
        typeof(SwitchMultilevelGet),
        typeof(SwitchMultilevelSupportedGet),
        typeof(SensorBinaryGet),
        typeof(SensorBinarySupportedGetSensor),
        typeof(SensorMultilevelGet),
        typeof(SensorMultilevelSupportedGetSensor),
        typeof(SensorMultilevelSupportedGetScale),
        typeof(MeterGet),
        typeof(MeterSupportedGet),
        typeof(NotificationSupportedGet),
        typeof(NotificationEventSupportedGet),
        typeof(SensorAlarmGet),
        typeof(SensorAlarmSupportedGet),
        typeof(CentralSceneSupportedGet),
        typeof(BatteryGet),
        typeof(WakeUpNoMoreInformation),
        typeof(SupervisionReport)
    ];

    /// <summary>The name of the decoded command when it is one of the read-only commands, otherwise null.</summary>
    public static string? TryGetName(ReadOnlySpan<byte> command)
    {
        var type = ZWaveCommandDecoder.Decode(command).GetType();
        return Commands.Contains(type) ? type.Name : null;
    }
}
