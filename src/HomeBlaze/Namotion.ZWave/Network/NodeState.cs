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
/// <see cref="InterviewProgress"/> is where the scheduler stands with the node's interview, and <see cref="InterviewOutcome"/>
/// the public outcome last derived from the state and raised, see <see cref="InterviewOutcomes.Compute"/>.
/// <see cref="IsDynamicRefreshDone"/> is set once the interview read the node's current values in this connection.
/// <see cref="ControllerProtocolInfo"/> is the protocol info as the controller reported it, which the node cache compares
/// at the next connect, while <see cref="ProtocolInfo"/> takes the device classes of the node information frame.
/// Until the interview is complete, <see cref="RetiredEndpoints"/> are the former Multi Channel endpoints it did not find
/// again, which it reuses for the indexes it finds. During a reinterview, <see cref="HeldCacheEntry"/> is what the node
/// cache keeps saving for the node until the new interview is complete.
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
    InterviewProgress InterviewProgress = InterviewProgress.NotStarted,
    ZWaveInterviewOutcome InterviewOutcome = ZWaveInterviewOutcome.NotStarted,
    ZWaveDeviceDescription? DeviceDescription = null,
    bool IsDynamicRefreshDone = false)
{
    public ImmutableArray<ZWaveEndpoint> RetiredEndpoints { get; init; } = [];

    public NodeCapture? HeldCacheEntry { get; init; }

    /// <summary>
    /// Whether the Wake Up Interval Report among the capability reports of <paramref name="root"/>, the state of the node's
    /// root, says 0 seconds: the node wakes up only when its user wakes it, and it is left awake until it falls asleep on
    /// its own instead of being sent back to sleep. During a reinterview, until the static part of Wake Up was interviewed
    /// again, the report of <see cref="HeldCacheEntry"/> decides.
    /// </summary>
    public bool HasManualWakeUpOnly(EndpointState root) => FindWakeUpInterval(root)?.Seconds == 0;

    private WakeUpIntervalReport? FindWakeUpInterval(EndpointState root)
    {
        var decidingRoot = HeldCacheEntry is { } held && !root.CommandClasses.GetValueOrDefault(ZWaveCommandClassId.WakeUp).IsInterviewed
            ? held.Endpoints[0].State
            : root;
        foreach (var report in decidingRoot.CapabilityReports)
        {
            if (report is WakeUpIntervalReport interval)
            {
                return interval;
            }
        }

        return null;
    }
}
