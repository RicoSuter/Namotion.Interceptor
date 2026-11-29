using System.Collections.Frozen;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Probe;

/// <summary>
/// The commands the interview and the refresh of the current values send with <c>SetWakeUpDestination</c> and
/// <c>ConfigureLifeline</c> off, Wake Up No More Information and the Supervision Report; an explicit list, as a name ending
/// in "Get" is no proof that a command only reads, such as Firmware Update Meta Data Request Get.
/// </summary>
internal static class ReadOnlyCommands
{
    /// <summary>The name of the decoded command when it is one of the read-only commands, otherwise null.</summary>
    public static string? TryGetName(ReadOnlySpan<byte> command)
    {
        var type = ZWaveCommandDecoder.Decode(command).GetType();
        return InterviewCommands.Types.Contains(type) || RefreshCommands.Types.Contains(type) ? type.Name : null;
    }

    // The command class steps and the static parts.
    private static class InterviewCommands
    {
        public static readonly FrozenSet<Type> Types =
        [
            typeof(ManufacturerSpecificGet),
            typeof(VersionGet),
            typeof(VersionCommandClassGet),
            typeof(MultiChannelEndPointGet),
            typeof(MultiChannelCapabilityGet),
            typeof(MultiChannelMultiInstanceGet),
            typeof(WakeUpIntervalCapabilitiesGet),
            typeof(WakeUpIntervalGet),
            typeof(AssociationGet),
            typeof(MultiChannelAssociationGet),
            typeof(SwitchMultilevelSupportedGet),
            typeof(SensorBinarySupportedGetSensor),
            typeof(SensorMultilevelSupportedGetSensor),
            typeof(SensorMultilevelSupportedGetScale),
            typeof(MeterSupportedGet),
            typeof(NotificationSupportedGet),
            typeof(NotificationEventSupportedGet),
            typeof(SensorAlarmSupportedGet),
            typeof(CentralSceneSupportedGet)
        ];
    }

    // The dynamic part and what the network sends on its own.
    private static class RefreshCommands
    {
        public static readonly FrozenSet<Type> Types =
        [
            typeof(BasicGet),
            typeof(SwitchBinaryGet),
            typeof(SwitchMultilevelGet),
            typeof(SensorBinaryGet),
            typeof(SensorMultilevelGet),
            typeof(MeterGet),
            typeof(SensorAlarmGet),
            typeof(NotificationGet),
            typeof(BatteryGet),
            typeof(WakeUpNoMoreInformation),
            typeof(SupervisionReport)
        ];
    }
}
