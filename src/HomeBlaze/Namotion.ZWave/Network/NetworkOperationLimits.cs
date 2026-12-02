namespace Namotion.ZWave.Network;

/// <summary>
/// Every time limit of adding and removing nodes. A confirmed one was checked against version 13 of INS13954, the 500
/// series programming guide, with the given sections. The guide may not match every library version exactly. The others
/// are not in it: each is either used by another implementation or our own choice, as its comment says. All of them run on
/// <see cref="ZWaveControllerOptions.TimeProvider"/>. Reading the node list and the SUC return route use the timeouts of
/// the options instead.
/// </summary>
internal static class NetworkOperationLimits
{
    /// <summary>
    /// LEARN_READY after the ACK of the start frame. Confirmed for adding (4.4.1.3.1). For removing, the limit of the guide
    /// (200 ms, 4.4.22.3.1) is too short for USB and network bridges, so the one for adding is used.
    /// </summary>
    public static readonly TimeSpan Ready = TimeSpan.FromSeconds(10);

    /// <summary>The default window for NODE_FOUND. Confirmed, see <see cref="MaximumWindow"/>.</summary>
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromSeconds(60);

    /// <summary>
    /// The longest window for NODE_FOUND, and its end after the driver took the start frame. Confirmed (4.4.1.3.2,
    /// 4.4.22.3.2). The time of the caller starts with LEARN_READY.
    /// </summary>
    public static readonly TimeSpan MaximumWindow = TimeSpan.FromSeconds(60);

    /// <summary>The assigned ID after NODE_FOUND while adding. Confirmed, as recommended (4.4.1.2.3).</summary>
    public static readonly TimeSpan AssignedId = TimeSpan.FromSeconds(60);

    /// <summary>
    /// A removal from NODE_FOUND, or from the reported ID without one, until DONE: the reported ID and DONE together.
    /// Confirmed, as required (4.4.22.3.3).
    /// </summary>
    public static readonly TimeSpan Removal = TimeSpan.FromSeconds(14);

    /// <summary>The answer to a STOP with a callback ID, after its ACK. Unconfirmed: the default callback timeout of zwave-js.</summary>
    public static readonly TimeSpan StopAnswer = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The ACK of a STOP of an operation, with all its repetitions. Unconfirmed: our choice, which covers the response
    /// (10 s) and the callback (30 s) of the command that is being sent, and its retries in most cases.
    /// </summary>
    public static readonly TimeSpan Cleanup = TimeSpan.FromSeconds(60);

    /// <summary>Both STOPs of a connect together. Unconfirmed: our choice.</summary>
    public static readonly TimeSpan StopOnConnect = TimeSpan.FromSeconds(5);

    /// <summary>The ACK of the STOP of a disposal, with the command that is being sent before it. Unconfirmed: our choice.</summary>
    public static readonly TimeSpan StopOnDisposal = TimeSpan.FromSeconds(5);

    /// <summary>The callback of RemoveFailedNode. Unconfirmed: another implementation uses it for a similar removal.</summary>
    public static readonly TimeSpan FailedNodeRemoval = TimeSpan.FromSeconds(125);

    /// <summary>The wait for the caller's work on the assigned ID before its node is published. Unconfirmed: our choice.</summary>
    public static readonly TimeSpan NodeIdAssignedCallback = TimeSpan.FromSeconds(10);

    /// <summary>How long the interviews of other nodes wait for the first interview of an added node. Unconfirmed: our choice.</summary>
    public static readonly TimeSpan InterviewPriority = TimeSpan.FromMinutes(2);

    // The parts of the limit of PROTOCOL_DONE. Confirmed (4.4.1.3.3).
    private static readonly TimeSpan ProtocolDoneBase = TimeSpan.FromSeconds(76);
    private static readonly TimeSpan ProtocolDonePerListeningNode = TimeSpan.FromMilliseconds(217);
    private static readonly TimeSpan ProtocolDonePerFrequentListeningNode = TimeSpan.FromMilliseconds(3517);
    private static readonly TimeSpan ProtocolDonePerNodeForController = TimeSpan.FromMilliseconds(732);

    /// <summary>
    /// PROTOCOL_DONE after the assigned ID while adding, which grows with the nodes the new node looks for, and for a
    /// controller with all of them, also those without protocol info. Confirmed, also its start (Table 19).
    /// </summary>
    public static TimeSpan GetProtocolDone(IEnumerable<ZWaveProtocolInfo> nodes, int nodeCount, bool isController)
    {
        var limit = ProtocolDoneBase;
        foreach (var node in nodes)
        {
            if (node.IsListening)
            {
                limit += ProtocolDonePerListeningNode;
            }
            else if (node.IsFrequentListening)
            {
                limit += ProtocolDonePerFrequentListeningNode;
            }
        }

        return isController ? limit + nodeCount * ProtocolDonePerNodeForController : limit;
    }
}
