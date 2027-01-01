using System.Runtime.CompilerServices;
using Namotion.ZWave.NodeCache;

namespace Namotion.ZWave;

/// <summary>
/// Options of a connection to a Z-Wave controller. A timeout or attempt count that zwave-js also has defaults to its value.
/// Every timeout must be positive and at most <see cref="uint.MaxValue"/> - 1 ms, the longest timer a task accepts.
/// </summary>
public sealed record ZWaveControllerOptions
{
    // The longest timeout Task.Delay and Task.WaitAsync accept.
    private static readonly TimeSpan MaximumTimeout = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    // The ranges zwave-js enforces for these timeouts.
    private static readonly TimeSpan MinimumCallbackTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan MinimumSendDataAbortTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan SendDataAbortMargin = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long to wait for the controller to acknowledge a frame, and for a write to complete; a write that takes longer
    /// fails the connection. Default: 1600 ms.
    /// </summary>
    public TimeSpan AcknowledgementTimeout { get; init; } = TimeSpan.FromMilliseconds(1600);

    /// <summary>
    /// How long to wait for the response to a request after it was acknowledged. Default: 10 s.
    /// </summary>
    public TimeSpan ResponseTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How long a frame may take from its start of frame byte to its last byte; an incomplete frame is dropped after
    /// it, and the bytes after its start of frame byte are parsed again. Default: 1500 ms.
    /// </summary>
    public TimeSpan FrameDeliveryTimeout { get; init; } = TimeSpan.FromMilliseconds(1500);

    /// <summary>
    /// How often a frame is written before the request fails, 1 to 10. Default: 3.
    /// </summary>
    public int MaximumSendAttempts { get; init; } = 3;

    /// <summary>
    /// How long to wait for the callback of a request after its response, such as the transmit report of SendData; at
    /// least 10 s. Default: 30 s. A slow 500-series controller may need up to 65 s.
    /// </summary>
    public TimeSpan CallbackTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How long after its response a SendData waits for its callback before SendDataAbort is written; the callback is still
    /// awaited until <see cref="CallbackTimeout"/>. At least 5 s and at most <see cref="CallbackTimeout"/> - 5 s.
    /// Default: 20 s.
    /// </summary>
    public TimeSpan SendDataAbortTimeout { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>
    /// How long a Get waits for the node's report after the node acknowledged the Get. Default: 1 s.
    /// </summary>
    public TimeSpan ReportTimeout { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How often a command is sent to a node that does not acknowledge it, 1 to 5. Pings are sent once. Default: 3.
    /// </summary>
    public int SendDataAttempts { get; init; } = 3;

    /// <summary>
    /// How long the queue of a node that can sleep must be idle after the node woke up before Wake Up No More Information
    /// sends it back to sleep. Default: 250 ms.
    /// </summary>
    public TimeSpan SendToSleepDelay { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// How often a node's interview is attempted before it is given up until the next connection, 1 to 10. Default: 5.
    /// </summary>
    public int InterviewAttempts { get; init; } = 5;

    /// <summary>
    /// Whether the interview sets the wake-up destination of a sleeping node to the controller when it is another node,
    /// with Wake Up Interval Set and the node's current interval, only to the nodes of <see cref="ActiveNodeIds"/>.
    /// Default: true.
    /// </summary>
    public bool SetWakeUpDestination { get; init; } = true;

    /// <summary>
    /// Whether the interview adds the controller to the lifeline (association group 1) of a Z-Wave Plus node that misses
    /// it, with Association Set or Multi Channel Association Set, only to the nodes of <see cref="ActiveNodeIds"/>. It
    /// never removes a member, and leaves a full group unchanged. A node that does not keep the controller gets the Set
    /// again in every connection. Default: true.
    /// </summary>
    public bool ConfigureLifeline { get; init; } = true;

    /// <summary>
    /// The nodes the controller sends frames to on its own, such as Supervision answers and the interview; null for all
    /// nodes. A node that <see cref="ZWaveController.StartAddNodeAsync"/> adds is active until the connection ends, also
    /// when its node ID is not in the set. Reports of other nodes are still raised, and explicit calls such as
    /// <see cref="ZWaveEndpoint.SendAsync"/> are not restricted.
    /// <see cref="ZWaveController.ConnectAsync"/> takes a snapshot of the set, so changing it afterwards has no effect.
    /// Default: null.
    /// </summary>
    public IReadOnlySet<byte>? ActiveNodeIds { get; init; }

    /// <summary>
    /// Whether the controller may add and remove nodes, which needs a STOP at each connect, so that it never keeps waiting
    /// for a device after a program that could not stop it. Off for a program that must only read, as nothing that changes
    /// what the controller does is sent then. Default: false.
    /// </summary>
    public bool StopNetworkManagementOnConnect { get; init; }

    /// <summary>
    /// Whether to read link diagnostics. Default: false. When set, the connect enables the controller's transmit reports if it
    /// lists SerialApiSetup and <see cref="StopNetworkManagementOnConnect"/> is set, routes and neighbors are read from the
    /// controller's memory, and transmissions and received commands are counted per node. Nothing is sent to the nodes for
    /// it. Without <see cref="StopNetworkManagementOnConnect"/>, the connect does not enable the transmit reports, as that
    /// would change what the controller does; reports the controller already sends are still used.
    /// </summary>
    public bool ReadLinkDiagnostics { get; init; }

    /// <summary>
    /// Where the static facts of the network are kept between connections, or null to interview every node on every
    /// connection. <see cref="ZWaveController.ConnectAsync"/> loads them, the interview saves them once its stages and
    /// results paused for 2 s and at once when a node is complete, one save at a time, and
    /// <see cref="ZWaveController.DisposeAsync"/> waits for the last save up to
    /// <see cref="NodeCacheSaveTimeout"/>. Default: null.
    /// </summary>
    public IZWaveNodeCache? NodeCache { get; init; }

    /// <summary>
    /// How long <see cref="ZWaveController.DisposeAsync"/> waits for the saves of the <see cref="NodeCache"/>; then it
    /// cancels the token of the save in progress and returns with a Warning. Default: 10 s.
    /// </summary>
    public TimeSpan NodeCacheSaveTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The time provider of every timeout and delay.
    /// </summary>
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;

    internal void Validate()
    {
        ValidateTimeout(AcknowledgementTimeout);
        ValidateTimeout(ResponseTimeout);
        ValidateTimeout(FrameDeliveryTimeout);
        ArgumentOutOfRangeException.ThrowIfLessThan(MaximumSendAttempts, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(MaximumSendAttempts, 10);
        ValidateTimeout(CallbackTimeout);
        ValidateTimeout(SendDataAbortTimeout);
        ValidateTimeout(ReportTimeout);
        ValidateTimeout(SendToSleepDelay);
        ValidateTimeout(NodeCacheSaveTimeout);
        ArgumentOutOfRangeException.ThrowIfLessThan(CallbackTimeout, MinimumCallbackTimeout);
        ArgumentOutOfRangeException.ThrowIfLessThan(SendDataAbortTimeout, MinimumSendDataAbortTimeout);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(SendDataAbortTimeout, CallbackTimeout - SendDataAbortMargin);
        ArgumentOutOfRangeException.ThrowIfLessThan(SendDataAttempts, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(SendDataAttempts, 5);
        ArgumentOutOfRangeException.ThrowIfLessThan(InterviewAttempts, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(InterviewAttempts, 10);
        ArgumentNullException.ThrowIfNull(TimeProvider);
    }

    private static void ValidateTimeout(TimeSpan timeout, [CallerArgumentExpression(nameof(timeout))] string? parameterName = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero, parameterName);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(timeout, MaximumTimeout, parameterName);
    }
}
