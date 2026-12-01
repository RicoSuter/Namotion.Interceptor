namespace Namotion.ZWave.Network;

/// <summary>
/// Every time limit of adding and removing nodes. None of them was checked against the official specification (INS13954,
/// the 500 series programming guide): a value is either one another implementation quotes or uses, or our own choice, as
/// its comment says. All of them run on <see cref="ZWaveControllerOptions.TimeProvider"/>. Reading the node list and the
/// SUC return route use the timeouts of the options instead.
/// </summary>
internal static class NetworkOperationLimits
{
    /// <summary>LEARN_READY after the ACK of the start frame. Unconfirmed: the default callback timeout of zwave-js.</summary>
    public static readonly TimeSpan Ready = TimeSpan.FromSeconds(30);

    /// <summary>The default window for NODE_FOUND. Unconfirmed: our choice; another implementation quotes 60 s.</summary>
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromMinutes(2);

    /// <summary>The longest window for NODE_FOUND. Unconfirmed: our choice.</summary>
    public static readonly TimeSpan MaximumWindow = TimeSpan.FromMinutes(5);

    /// <summary>The assigned ID after NODE_FOUND while adding. Unconfirmed: quoted elsewhere as recommended.</summary>
    public static readonly TimeSpan AssignedId = TimeSpan.FromSeconds(60);

    /// <summary>The reported ID after NODE_FOUND while removing. Unconfirmed: quoted elsewhere as required.</summary>
    public static readonly TimeSpan ReportedId = TimeSpan.FromSeconds(14);

    /// <summary>DONE after the reported ID while removing. Unconfirmed: our choice, like the default callback timeout of zwave-js.</summary>
    public static readonly TimeSpan RemovalDone = TimeSpan.FromSeconds(30);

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

    /// <summary>The wait for the caller's work on the assigned ID before its node is published. Our choice.</summary>
    public static readonly TimeSpan NodeIdAssignedCallback = TimeSpan.FromSeconds(10);

    /// <summary>How long the interviews of other nodes wait for the first interview of an added node. Approved.</summary>
    public static readonly TimeSpan InterviewPriority = TimeSpan.FromMinutes(2);

    // The parts of the limit of PROTOCOL_DONE. Unconfirmed: quoted elsewhere from INS13954.
    private static readonly TimeSpan ProtocolDoneBase = TimeSpan.FromSeconds(76);
    private static readonly TimeSpan ProtocolDonePerListeningNode = TimeSpan.FromMilliseconds(217);
    private static readonly TimeSpan ProtocolDonePerFrequentListeningNode = TimeSpan.FromMilliseconds(3517);
    private static readonly TimeSpan ProtocolDonePerNodeForController = TimeSpan.FromMilliseconds(732);

    /// <summary>
    /// PROTOCOL_DONE after the assigned ID while adding, which grows with the nodes the new node looks for, and for a
    /// controller with all of them, also those without protocol info.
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
