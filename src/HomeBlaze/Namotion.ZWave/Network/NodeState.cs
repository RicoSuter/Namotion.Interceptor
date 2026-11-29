using System.Collections.Immutable;

namespace Namotion.ZWave.Network;

/// <summary>
/// An immutable snapshot of a node. <see cref="ActivitySequence"/> counts the frames received from the node, so that a
/// status change decided from a transmission is dropped when the node sent something meanwhile, and
/// <see cref="WakeUpSequence"/> counts those that show a sleeping node is awake: a Wake Up Notification, a Get or a node
/// information frame. <see cref="DeadSequence"/> counts the times the node became dead, so that a failure handled after
/// the node is alive again is still recognized as one that happened while it was dead. While <see cref="KeepAwakeCount"/>
/// is above 0, an awake node is not sent back to sleep.
/// <see cref="InterviewOutcome"/> is how the node's last interview of this connection ended, null while none ended.
/// </summary>
internal sealed record NodeState(
    ZWaveProtocolInfo ProtocolInfo,
    ZWaveNodeStatus Status,
    ImmutableArray<ZWaveEndpoint> Endpoints,
    long ActivitySequence = 0,
    long WakeUpSequence = 0,
    long DeadSequence = 0,
    int KeepAwakeCount = 0,
    ZWaveInterviewStage InterviewStage = ZWaveInterviewStage.None,
    InterviewOutcome? InterviewOutcome = null);
