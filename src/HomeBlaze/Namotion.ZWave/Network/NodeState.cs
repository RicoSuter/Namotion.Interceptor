using System.Collections.Immutable;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.DeviceDatabase;

namespace Namotion.ZWave.Network;

/// <summary>
/// An immutable snapshot of a node. <see cref="ActivitySequence"/> counts the frames received from the node, so that a
/// status change decided from a transmission is dropped when the node sent something meanwhile, and
/// <see cref="WakeUpSequence"/> counts those that show a sleeping node is awake: a Wake Up Notification, a Get or a node
/// information frame. <see cref="DeadSequence"/> counts the times the node became dead, so that a failure handled after
/// the node is alive again is still recognized as one that happened while it was dead. While <see cref="KeepAwakeCount"/>
/// is above 0, an awake node is not sent back to sleep.
/// <see cref="InterviewOutcome"/> is how the node's last interview of this connection ended, null while none ended.
/// <see cref="IsDynamicRefreshDone"/> is set once the interview read the node's current values in this connection.
/// <see cref="ControllerProtocolInfo"/> is the protocol info as the controller reported it, which the node cache compares
/// at the next connect, while <see cref="ProtocolInfo"/> takes the device classes of the node information frame.
/// </summary>
internal sealed record NodeState(
    ZWaveProtocolInfo ProtocolInfo,
    ZWaveProtocolInfo ControllerProtocolInfo,
    ZWaveNodeStatus Status,
    ImmutableArray<ZWaveEndpoint> Endpoints,
    long ActivitySequence = 0,
    long WakeUpSequence = 0,
    long DeadSequence = 0,
    int KeepAwakeCount = 0,
    ZWaveInterviewStage InterviewStage = ZWaveInterviewStage.None,
    InterviewOutcome? InterviewOutcome = null,
    ZWaveDeviceDescription? DeviceDescription = null,
    bool IsDynamicRefreshDone = false)
{
    /// <summary>
    /// Whether the root's Wake Up Interval Report among its capability reports says 0 seconds: the node wakes up only when
    /// its user wakes it, and it is left awake until it falls asleep on its own instead of being sent back to sleep.
    /// </summary>
    public bool HasManualWakeUpOnly => Endpoints[0].GetCapabilityReport<WakeUpIntervalReport>()?.Seconds == 0;
}
